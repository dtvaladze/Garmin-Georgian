using System.Runtime.InteropServices;
using GarminInspect.Core;
using Windows.Win32;
using Windows.Win32.Devices.PortableDevices;
using Windows.Win32.Foundation;
using static Windows.Win32.PInvoke;

namespace GarminInspect;

// WPD object IDs, enumeration and session setup adapted from georgian-for-garmin
// (MIT), crates/core/src/wpd/device.rs. All calls run synchronously on the MTA thread.
internal sealed partial class WpdSource : IWatchReader
{
    private const uint GENERIC_READ = 0x80000000;
    private const uint STGM_READ = 0;
    private static readonly Guid Association = new("30010000-AE6C-4804-98BA-C57B46965FE7");
    private readonly IPortableDevice device;
    private readonly IPortableDeviceContent content;
    private readonly IPortableDeviceProperties properties;
    private readonly IPortableDeviceResources resources;
    private readonly IPortableDeviceKeyCollection keys;
    private readonly ComScope session = new();

    // Each scope owns only the references returned to it by COM. In particular,
    // discard the per-object property bags as we walk the probe window.
    private sealed class ComScope : IDisposable
    {
        private readonly Stack<object> owned = new();
        public T Own<T>(T item) where T : class
        {
            owned.Push(item);
            return item;
        }

        public IPortableDeviceValues Values() => Own((IPortableDeviceValues)new PortableDeviceValues());

        public void Dispose()
        {
            while (owned.TryPop(out var item)) Marshal.ReleaseComObject(item);
        }
    }

    internal static unsafe List<string> DeviceIds()
    {
        using var scope = new ComScope();
        var manager = scope.Own((IPortableDeviceManager)new PortableDeviceManager());
        manager.RefreshDeviceList();
        uint count = 0;
        manager.GetDevices(null,ref count);
        if (count == 0) return [];
        if (count > 4096) throw new InvalidDataException();
        var ids = new PWSTR[count];
        try
        {
            fixed (PWSTR* ptr = ids) manager.GetDevices(ptr,ref count);
            if (count > ids.Length) throw new InvalidDataException();
            List<string> devices = [];
            for (int i = 0; i < count; i++)
            {
                if (ids[i].Value == null) continue;
                devices.Add(ids[i].ToString());
            }
            return devices;
        }
        finally { Free(ids); }
    }

    private static unsafe void Free(PWSTR[] items)
    {
        foreach (var item in items) Marshal.FreeCoTaskMem((nint)item.Value);
        Array.Clear(items);
    }

    internal WpdSource(string id)
    {
        if (!Mtp.IsGarmin(id)) throw new InvalidOperationException();
        using var setup = new ComScope();
        var client = setup.Values();
        client.SetUnsignedIntegerValue(WPD_CLIENT_DESIRED_ACCESS,GENERIC_READ);
        client.SetStringValue(WPD_CLIENT_NAME,"garmin-inspect");
        client.SetUnsignedIntegerValue(WPD_CLIENT_MAJOR_VERSION,1);
        client.SetUnsignedIntegerValue(WPD_CLIENT_MINOR_VERSION,0);
        client.SetUnsignedIntegerValue(WPD_CLIENT_REVISION,0);
        client.SetUnsignedIntegerValue(WPD_CLIENT_SECURITY_QUALITY_OF_SERVICE,0x00020000);

        device = session.Own((IPortableDevice)new PortableDeviceFTM());
        bool opened = false;
        try
        {
            device.Open(id,client);
            opened = true;
            device.Content(out var c);
            content = session.Own(c);
            content.Properties(out var p);
            properties = session.Own(p);
            content.Transfer(out var r);
            resources = session.Own(r);
            keys = session.Own((IPortableDeviceKeyCollection)new PortableDeviceKeyCollection());
            keys.Add(WPD_OBJECT_PARENT_ID);
            keys.Add(WPD_OBJECT_NAME);
            keys.Add(WPD_OBJECT_ORIGINAL_FILE_NAME);
            keys.Add(WPD_OBJECT_FORMAT);
            keys.Add(WPD_OBJECT_CONTENT_TYPE);
            keys.Add(WPD_OBJECT_SIZE);
            keys.Add(WPD_OBJECT_CONTAINER_FUNCTIONAL_OBJECT_ID);
        }
        catch
        {
            if (opened) Dispose();
            else session.Dispose();
            throw;
        }
    }

    public void Dispose()
    {
        try { device.Close(); }
        finally { session.Dispose(); }
    }

    public IReadOnlyList<uint> StorageIds() => Enumerate("DEVICE",'s');

    public IReadOnlyList<uint> Children(uint storage, uint parent) =>
        Enumerate(parent == 0 ? $"s{storage:X}" : $"o{parent:X}",'o');

    public int UnreadableIds { get; private set; }

    private unsafe List<uint> Enumerate(string parent, char prefix)
    {
        using var scope = new ComScope();
        content.EnumObjects(0,parent,null,out var objects);
        scope.Own(objects);
        var result = new List<uint>();
        var batch = new PWSTR[32];
        int total = 0;
        while (true)
        {
            try
            {
                uint fetched = 0;
                var hr = objects.Next(batch,ref fetched);
                hr.ThrowOnFailure();
                if (fetched > batch.Length || (total += (int)fetched) > 1_048_576)
                    throw new InvalidDataException();
                for (int i = 0; i < fetched; i++)
                    if (batch[i].Value != null && Mtp.Id(batch[i].ToString(),prefix) is uint id)
                        result.Add(id);
                    else if (prefix == 'o') UnreadableIds++;
                if (hr.Value != 0 || fetched == 0) return result;
            }
            finally { Free(batch); }
        }
    }

    private static unsafe string? StringValue(IPortableDeviceValues values, PROPERTYKEY key)
    {
        PWSTR value = default;
        try
        {
            values.GetStringValue(key,out value);
            return value.Value == null ? null : value.ToString();
        }
        catch (Exception e) when (MissingProperty(e)) { return null; }
        finally { Marshal.FreeCoTaskMem((nint)value.Value); }
    }

    // Windows stores the reason for a missing property in its place.
    private static string PropertyError(IPortableDeviceValues values, PROPERTYKEY key)
    {
        try
        {
            values.GetErrorValue(key,out var error);
            return $" (0x{error.Value:X8})";
        }
        catch (Exception e) when (MissingProperty(e)) { return ""; }
    }

    private static bool MissingProperty(Exception e) =>
        Mtp.Classify(e) == Failure.Missing || e is COMException or ArgumentException or InvalidCastException
        && Mtp.Classify(e) == Failure.Other;

    private static Guid? GuidValue(IPortableDeviceValues values, PROPERTYKEY key)
    {
        try
        {
            values.GetGuidValue(key,out var guid);
            return guid;
        }
        catch (Exception e) when (MissingProperty(e)) { return null; }
    }

    private MtpObject? WindowsInfo(uint handle, out string note)
    {
        using var scope = new ComScope();
        note = "answered";
        try
        {
            properties.GetValues($"o{handle:X}",keys,out var values);
            scope.Own(values);
            var parentId = StringValue(values,WPD_OBJECT_PARENT_ID);
            note = "gave no parent" + PropertyError(values,WPD_OBJECT_PARENT_ID);
            if (parentId == null) return null;
            note = "gave no storage" + PropertyError(values,WPD_OBJECT_CONTAINER_FUNCTIONAL_OBJECT_ID);
            if (Mtp.Id(StringValue(values,WPD_OBJECT_CONTAINER_FUNCTIONAL_OBJECT_ID),'s') is not uint storage)
                return null;
            uint? parent = Mtp.Id(parentId,'s') == storage ? 0u : Mtp.Id(parentId,'o');
            note = "gave an unknown parent";
            if (parent == null) return null;
            note = "gave no name" + PropertyError(values,WPD_OBJECT_ORIGINAL_FILE_NAME);
            bool folder = GuidValue(values,WPD_OBJECT_CONTENT_TYPE) == WPD_CONTENT_TYPE_FOLDER ||
                          GuidValue(values,WPD_OBJECT_FORMAT) == Association;
            // Hidden objects may lack the original file name. Upstream falls back for files as well.
            string? name = StringValue(values,WPD_OBJECT_ORIGINAL_FILE_NAME) ?? StringValue(values,WPD_OBJECT_NAME);
            if (name == null) return null;
            note = "answered";

            long? size = null;
            if (!folder)
            {
                try
                {
                    values.GetUnsignedLargeIntegerValue(WPD_OBJECT_SIZE,out var n);
                    if (n <= long.MaxValue) size = (long)n;
                }
                catch (Exception e) when (MissingProperty(e)) { }
            }
            return new MtpObject(handle,storage,parent.Value,name,folder,size);
        }
        catch (Exception e) when (Mtp.Classify(e) == Failure.Missing)
        {
            note = $"failed 0x{e.HResult:X8}";
            return null;
        }
    }

    public long? FreeBytes(uint storage)
    {
        using var scope = new ComScope();
        try
        {
            var wanted = scope.Own((IPortableDeviceKeyCollection)new PortableDeviceKeyCollection());
            wanted.Add(WPD_STORAGE_FREE_SPACE_IN_BYTES);
            properties.GetValues($"s{storage:X}",wanted,out var values);
            scope.Own(values);
            values.GetUnsignedLargeIntegerValue(WPD_STORAGE_FREE_SPACE_IN_BYTES,out var free);
            return free <= long.MaxValue ? (long)free : null;
        }
        catch (Exception e) when (MissingProperty(e)) { return null; }
    }

    public unsafe void Read(MtpObject file, Stream destination, long cap)
    {
        ReadPolicy.RequireAllowed(this,file);
        // Windows cannot open a hidden font it does not know. Read that one from the watch itself.
        if (lookupNotes.ContainsKey(file.Handle) && FontNames.IsResource(file.Name))
        {
            Transfer(Mtp.GetObject,destination,cap,file.Handle);
            return;
        }
        using var scope = new ComScope();
        uint optimal = 0;
        resources.GetStream($"o{file.Handle:X}",WPD_RESOURCE_DEFAULT,STGM_READ,ref optimal,out var stream);
        scope.Own(stream);
        var buffer = new byte[Chunk(optimal)];
        long remaining = cap;
        fixed (byte* ptr = buffer)
        {
            while (true)
            {
                uint want = (uint)Math.Min(buffer.Length,remaining + 1);
                uint got = 0;
                stream.Read(ptr,want,&got).ThrowOnFailure();
                if (got == 0) break;
                if (got > want || got > remaining) throw new InvalidDataException();
                destination.Write(buffer,0,(int)got);
                remaining -= got;
            }
        }
    }

    private static uint Chunk(uint n) => n == 0 ? 65536 : Math.Min(n,1024 * 1024);
}
