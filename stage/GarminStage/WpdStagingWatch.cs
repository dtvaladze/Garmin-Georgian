using System.Runtime.InteropServices;
using System.Security.Cryptography;
using GarminInspect;
using GarminInspect.Core;
using GarminStage.Core;
using Windows.Win32;
using Windows.Win32.Devices.PortableDevices;
using Windows.Win32.Foundation;
using Windows.Win32.System.Com;
using Windows.Win32.System.Com.StructuredStorage;
using Windows.Win32.System.Variant;
using static Windows.Win32.PInvoke;

namespace GarminStage;

// Every read goes through the inspector's read-only connection. The second connection exists for one
// Create or one Delete, and is opened first: if Windows refuses it, nothing has been sent yet.
// Object creation and deletion adapted from georgian-for-garmin (MIT), crates/core/src/wpd/device.rs.
internal sealed class WpdStagingWatch : IStagingWatch
{
    private const uint GENERIC_READ = 0x80000000, GENERIC_WRITE = 0x40000000;
    private readonly StageTarget target;
    private readonly IWatchReader reader;
    private readonly IPortableDevice device;
    private readonly IPortableDeviceContent content;
    private bool used;

    internal WpdStagingWatch(string id, StageTarget target)
    {
        if (!StageTarget.Approved.Contains(target) || !Mtp.IsGarmin(id)) throw new InvalidOperationException();
        this.target = target;
        reader = ReadOnlyWatch.OpenReader(id);
        IPortableDevice? opening = null;
        bool opened = false;
        try
        {
            var client = (IPortableDeviceValues)new PortableDeviceValues();
            try
            {
                client.SetUnsignedIntegerValue(WPD_CLIENT_DESIRED_ACCESS,GENERIC_READ | GENERIC_WRITE);
                client.SetStringValue(WPD_CLIENT_NAME,"garmin-stage");
                client.SetUnsignedIntegerValue(WPD_CLIENT_MAJOR_VERSION,1);
                client.SetUnsignedIntegerValue(WPD_CLIENT_MINOR_VERSION,0);
                client.SetUnsignedIntegerValue(WPD_CLIENT_REVISION,0);
                client.SetUnsignedIntegerValue(WPD_CLIENT_SECURITY_QUALITY_OF_SERVICE,0x00020000);
                opening = (IPortableDevice)new PortableDeviceFTM();
                opening.Open(id,client);
                opened = true;
            }
            finally { Marshal.ReleaseComObject(client); }
            opening.Content(out content);
            device = opening;
        }
        catch
        {
            if (opened) try { opening!.Close(); } catch (Exception) { }
            if (opening != null) Marshal.ReleaseComObject(opening);
            reader.Dispose();
            throw;
        }
    }

    // The last guard, independent of the checks before it: one use, one name, two known contents.
    private void RequireApproved(string name, ReadOnlySpan<byte> data)
    {
        string hash = Convert.ToHexStringLower(SHA256.HashData(data));
        if (used || name != target.Part + ".tmp" ||
            !(hash == target.BuildSha256 && data.Length == target.BuildBytes ||
              hash == target.OriginalSha256 && data.Length == target.OriginalBytes))
            throw new InvalidOperationException();
        used = true;
    }

    public unsafe uint Create(uint storage, uint parent, string name, ReadOnlyMemory<byte> data)
    {
        RequireApproved(name,data.Span);
        var values = (IPortableDeviceValues)new PortableDeviceValues();
        IStream? stream = null;
        try
        {
            values.SetStringValue(WPD_OBJECT_PARENT_ID,$"o{parent:X}");
            values.SetStringValue(WPD_OBJECT_NAME,name);
            values.SetStringValue(WPD_OBJECT_ORIGINAL_FILE_NAME,name);
            values.SetUnsignedLargeIntegerValue(WPD_OBJECT_SIZE,(ulong)data.Length);
            values.SetGuidValue(WPD_OBJECT_FORMAT,WPD_OBJECT_FORMAT_UNSPECIFIED);
            values.SetGuidValue(WPD_OBJECT_CONTENT_TYPE,WPD_CONTENT_TYPE_GENERIC_FILE);
            uint optimal = 0;
            content.CreateObjectWithPropertiesAndData(values,out stream,ref optimal,null);
            try
            {
                int chunk = optimal == 0 ? 65536 : (int)Math.Min(optimal,1024 * 1024);
                fixed (byte* start = data.Span)
                {
                    for (int offset = 0; offset < data.Length;)
                    {
                        uint size = (uint)Math.Min(chunk,data.Length - offset), wrote = 0;
                        stream.Write(start + offset,size,&wrote).ThrowOnFailure();
                        if (wrote == 0 || wrote > size) throw new IOException();
                        offset += (int)wrote;
                    }
                }
                // Windows creates the file on the watch only here.
                stream.Commit(STGC.STGC_DEFAULT);
            }
            catch
            {
                try { stream.Revert(); } catch (Exception) { }
                throw;
            }
            PWSTR id = default;
            ((IPortableDeviceDataStream)stream).GetObjectID(&id);
            try
            {
                return Mtp.Id(id.ToString(),'o') ?? throw new DeviceDataException("Unknown new object.");
            }
            finally { Marshal.FreeCoTaskMem((nint)id.Value); }
        }
        finally
        {
            if (stream != null) Marshal.ReleaseComObject(stream);
            Marshal.ReleaseComObject(values);
        }
    }

    public unsafe void Delete(MtpObject file)
    {
        if (used || file.IsFolder || file.Name != target.Part + ".tmp") throw new InvalidOperationException();
        used = true;
        var ids = (IPortableDevicePropVariantCollection)new PortableDevicePropVariantCollection();
        try
        {
            fixed (char* id = $"o{file.Handle:X}")
            {
                PROPVARIANT value = default;
                value.vt = VARENUM.VT_LPWSTR;
                value.pwszVal = new PWSTR(id);
                ids.Add(value);
            }
            // Success is judged by looking for the file afterwards, not by this answer.
            IPortableDevicePropVariantCollection? results = null;
            content.Delete((uint)DELETE_OBJECT_OPTIONS.PORTABLE_DEVICE_DELETE_NO_RECURSION,ids,ref results);
            if (results != null) Marshal.ReleaseComObject(results);
        }
        finally { Marshal.ReleaseComObject(ids); }
    }

    public IReadOnlyList<uint> StorageIds() => reader.StorageIds();
    public IReadOnlyList<uint> Children(uint storage, uint parent)
    {
        var children = reader.Children(storage,parent);
        if (reader.UnreadableIds != 0) throw new DeviceDataException("Incomplete object listing.");
        return children;
    }

    public MtpObject? ObjectInfo(uint handle) => reader.ObjectInfo(handle);
    public MtpObject? AskWatch(uint handle) => reader.AskWatch(handle);
    public bool? ReadOnly(uint handle) => reader.ReadOnly(handle);
    public void Read(MtpObject file, Stream destination, long cap) => reader.Read(file,destination,cap);
    public IReadOnlyList<ushort>? TryDeviceInfo() => reader.TryDeviceInfo();
    public IReadOnlyList<uint>? TryGarminObjectIds(uint storage, uint parent) => reader.TryGarminObjectIds(storage,parent);
    public string? LookupNote(uint handle) => reader.LookupNote(handle);
    public long? FreeBytes(uint storage) => reader.FreeBytes(storage);

    public void Dispose()
    {
        try { device.Close(); }
        finally
        {
            Marshal.ReleaseComObject(content);
            Marshal.ReleaseComObject(device);
            reader.Dispose();
        }
    }
}
