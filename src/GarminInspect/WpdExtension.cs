using System.Runtime.InteropServices;
using GarminInspect.Core;
using Windows.Win32;
using Windows.Win32.Devices.PortableDevices;
using Windows.Win32.Foundation;
using Windows.Win32.System.Com.StructuredStorage;
using Windows.Win32.System.Variant;
using static Windows.Win32.PInvoke;

namespace GarminInspect;

// Data-in protocol adapted from georgian-for-garmin (MIT), wpd/device.rs.
// These value bags are local command parameters, never device object properties.
internal sealed partial class WpdSource
{
    private const uint FILE_READ_ACCESS = 1;
    private IReadOnlyList<ushort>? operations;
    private bool denied;
    private uint lastResponse;
    private readonly HashSet<uint> vendorListed = [];
    private readonly Dictionary<uint,string> lookupNotes = [];

    public IReadOnlyList<ushort>? TryDeviceInfo() =>
        operations ??= Array.AsReadOnly(Mtp.Operations(Exchange(Mtp.DeviceInfo)));

    public IReadOnlyList<uint>? TryGarminObjectIds(uint storage, uint parent)
    {
        var ids = Mtp.Handles(Exchange(Mtp.GarminObjectIds,storage,parent));
        vendorListed.UnionWith(ids);
        return ids;
    }

    public string? LookupNote(uint handle) => lookupNotes.GetValueOrDefault(handle);

    public MtpObject? ObjectInfo(uint handle)
    {
        var item = WindowsInfo(handle,out string windows);
        // Ask the watch itself only about objects it listed as hidden, never while probing.
        if (item != null || !vendorListed.Contains(handle)) return item;
        item = WatchInfo(handle,out string watch);
        lookupNotes[handle] = $"Windows {windows}; watch {watch}";
        return item;
    }

    private MtpObject? WatchInfo(uint handle, out string note)
    {
        note = "not asked";
        if (denied) return null;
        lastResponse = 0;
        try
        {
            var item = Mtp.Object(handle,Exchange(Mtp.ObjectInfo,handle));
            note = item == null ? "gave an unreadable answer" : "answered";
            return item;
        }
        catch (Exception e) when (e is not DeviceDataException &&
            Mtp.Classify(e) is not (Failure.Busy or Failure.Disconnected))
        {
            note = lastResponse != 0 ? $"responded 0x{lastResponse:X4}" : $"failed 0x{e.HResult:X8}";
            return null;
        }
    }

    public MtpObject? AskWatch(uint handle)
    {
        const uint InvalidObjectHandle = 0x2009;
        if (denied) throw new UnauthorizedAccessException();
        lastResponse = 0;
        try
        {
            return Mtp.Object(handle,Exchange(Mtp.ObjectInfo,handle)) ??
                throw new DeviceDataException("Unreadable object details.");
        }
        catch (COMException) when (lastResponse == InvalidObjectHandle) { return null; }
    }

    public bool? ReadOnly(uint handle)
    {
        if (denied) return null;
        try { return Mtp.Protection(Exchange(Mtp.ObjectInfo,handle)); }
        catch (Exception e) when (e is not DeviceDataException &&
            Mtp.Classify(e) is not (Failure.Busy or Failure.Disconnected))
        {
            return null;
        }
    }

    private static IPortableDeviceValues Command(ComScope scope, PROPERTYKEY key)
    {
        var args = scope.Values();
        args.SetGuidValue(WPD_PROPERTY_COMMON_COMMAND_CATEGORY,key.fmtid);
        args.SetUnsignedIntegerValue(WPD_PROPERTY_COMMON_COMMAND_ID,key.pid);
        // Issue every command as a read-only IOCTL. Without this, Windows asks for more access than
        // our GENERIC_READ handle has and refuses. Documented for IPortableDevice::SendCommand.
        args.SetUnsignedIntegerValue(WPD_API_OPTION_IOCTL_ACCESS,FILE_READ_ACCESS);
        return args;
    }

    private IPortableDeviceValues Send(ComScope scope, IPortableDeviceValues args)
    {
        device.SendCommand(0,args,out var result);
        scope.Own(result);
        HRESULT status;
        try { result.GetErrorValue(WPD_PROPERTY_COMMON_HRESULT,out status); }
        catch (Exception e) when (MissingProperty(e)) { return result; }
        status.ThrowOnFailure();
        return result;
    }

    private byte[] Exchange(ushort operation, params uint[] parameters)
    {
        using var memory = new MemoryStream();
        Transfer(operation,memory,8 * 1024 * 1024,parameters);
        return memory.ToArray();
    }

    private void Transfer(ushort operation, Stream destination, long cap, params uint[] parameters)
    {
        Mtp.Validate(operation,operations);
        using var scope = new ComScope();
        var start = Command(scope,WPD_COMMAND_MTP_EXT_EXECUTE_COMMAND_WITH_DATA_TO_READ);
        start.SetUnsignedIntegerValue(WPD_PROPERTY_MTP_EXT_OPERATION_CODE,operation);
        var args = scope.Own((IPortableDevicePropVariantCollection)new PortableDevicePropVariantCollection());
        foreach (var parameter in parameters)
        {
            PROPVARIANT variant = default;
            variant.vt = VARENUM.VT_UI4;
            variant.ulVal = parameter;
            args.Add(variant);
        }
        start.SetIPortableDevicePropVariantCollectionValue(WPD_PROPERTY_MTP_EXT_OPERATION_PARAMS,args);

        try
        {
            // A refusal here is clean: nothing was started, so the caller may fall back.
            var started = Send(scope,start);
            uint response;
            string? context = null;
            bool received = false;
            try
            {
                context = StringValue(started,WPD_PROPERTY_MTP_EXT_TRANSFER_CONTEXT)
                    ?? throw new InvalidDataException();
                Receive(started,context,destination,cap);
                received = true;
                response = End(context);
            }
            catch (Exception e)
            {
                // Always try to end a started transfer, but do not use this session again:
                // unread data can leave Windows and the watch out of step.
                if (context != null && !received)
                    try { End(context); } catch { }
                if (Mtp.Classify(e) == Failure.Disconnected) throw;
                throw new DeviceDataException("Unfinished transfer. Unplug and reconnect the watch.") { WindowsError = e.HResult };
            }
            lastResponse = response;
            switch (response)
            {
                case 0x2001: return;
                case 0x200F: throw new UnauthorizedAccessException();
                case 0x2019: throw new COMException("Device busy.",unchecked((int)0x800700AA));
                // Windows' form of an MTP response code. Classify knows which ones end the session.
                default: throw new COMException("MTP error.",unchecked((int)(0x802A0000 | response)));
            }
        }
        catch (Exception e) when (Mtp.Classify(e) == Failure.Denied)
        {
            denied = true;
            throw;
        }
    }

    private unsafe void Receive(IPortableDeviceValues started, string context, Stream destination, long cap)
    {
        started.GetUnsignedLargeIntegerValue(WPD_PROPERTY_MTP_EXT_TRANSFER_TOTAL_DATA_SIZE,out var total);
        if (total > (ulong)cap) throw new InvalidDataException();
        uint optimal;
        try { started.GetUnsignedIntegerValue(WPD_PROPERTY_MTP_EXT_OPTIMAL_TRANSFER_BUFFER_SIZE,out optimal); }
        catch (Exception e) when (MissingProperty(e)) { optimal = 0; }
        var buffer = new byte[(int)Math.Min(Chunk(optimal),total)];
        long remaining = (long)total;
        while (remaining > 0)
        {
            using var scope = new ComScope();
            int want = (int)Math.Min(remaining,buffer.Length);
            var args = Command(scope,WPD_COMMAND_MTP_EXT_READ_DATA);
            args.SetStringValue(WPD_PROPERTY_MTP_EXT_TRANSFER_CONTEXT,context);
            args.SetUnsignedIntegerValue(WPD_PROPERTY_MTP_EXT_TRANSFER_NUM_BYTES_TO_READ,(uint)want);
            var key = WPD_PROPERTY_MTP_EXT_TRANSFER_DATA;
            args.SetBufferValue(&key,buffer,(uint)want);
            var result = Send(scope,args);
            result.GetUnsignedIntegerValue(WPD_PROPERTY_MTP_EXT_TRANSFER_NUM_BYTES_READ,out uint got);
            if (got == 0 || got > want) throw new InvalidDataException();
            byte* ptr = null;
            try
            {
                result.GetBufferValue(key,&ptr,out var length);
                if (ptr == null || got > length) throw new InvalidDataException();
                destination.Write(new ReadOnlySpan<byte>(ptr,(int)got));
                remaining -= got;
            }
            finally { Marshal.FreeCoTaskMem((nint)ptr); }
        }
    }

    private uint End(string context)
    {
        using var scope = new ComScope();
        var args = Command(scope,WPD_COMMAND_MTP_EXT_END_DATA_TRANSFER);
        args.SetStringValue(WPD_PROPERTY_MTP_EXT_TRANSFER_CONTEXT,context);
        var ended = Send(scope,args);
        ended.GetUnsignedIntegerValue(WPD_PROPERTY_MTP_EXT_RESPONSE_CODE,out var code);
        return code;
    }
}
