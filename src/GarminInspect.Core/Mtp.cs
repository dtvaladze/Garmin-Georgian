using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace GarminInspect.Core;

// Read-only portions adapted from georgian-for-garmin (MIT), wpd.rs and ptp.rs.
public record MtpObject(uint Handle, uint Storage, uint Parent, string Name, bool IsFolder, long? Size);

public interface IReadOnlyMtpSource : IDisposable
{
    IReadOnlyList<uint> StorageIds();
    IReadOnlyList<uint> Children(uint storage, uint parent);
    MtpObject? ObjectInfo(uint handle);
    bool? ReadOnly(uint handle);
    void Read(MtpObject file, Stream destination, long cap);
    IReadOnlyList<ushort>? TryDeviceInfo();
    IReadOnlyList<uint>? TryGarminObjectIds(uint storage, uint parent);
    // How details of a hidden object were obtained: fixed text and error codes only.
    string? LookupNote(uint handle) => null;
    long? FreeBytes(uint storage) => null;
}

public enum Failure { Missing, Busy, Denied, Disconnected, Other }

public static partial class Mtp
{
    public const ushort DeviceInfo = 0x1001, ObjectInfo = 0x1008, GetObject = 0x1009, GarminObjectIds = 0x9002;

    public static void Validate(ushort operation, IReadOnlyList<ushort>? supported)
    {
        if (operation is DeviceInfo or ObjectInfo) return;
        if (operation is GetObject or GarminObjectIds && supported?.Contains(operation) == true) return;
        throw new InvalidOperationException("Operation outside the read-only allowlist.");
    }

    public static Failure Classify(Exception ex) => (uint)ex.HResult switch
    {
        0x80070002 or 0x80070003 or 0x80070490 => Failure.Missing,
        0x80070005 or 0x80030005 => Failure.Denied,
        0x80070020 or 0x80070021 or 0x800700AA or 0x800700E7 or 0x802A0001 => Failure.Busy,
        0x80070015 or 0x800701B1 or 0x8007048F or 0x80070651 => Failure.Disconnected,
        // The Windows service behind the session is gone.
        0x80010007 or 0x80010108 or 0x800706BA or 0x800706BE => Failure.Disconnected,
        // Timed out or hung: the session cannot be trusted, so stop as if unplugged.
        0x80070079 or 0x800705B4 or 0x802A0006 => Failure.Disconnected,
        // MTP: session not open, invalid transaction, incomplete transfer.
        0x802A2003 or 0x802A2004 or 0x802A2007 => Failure.Disconnected,
        _ => Failure.Other
    };

    // Use the first USB hardware component only. Later path segments can be serials.
    [GeneratedRegex(@"(?:\A|usb[#\\])vid_([0-9a-f]{4})(?:&pid_([0-9a-f]{4})(?=[#\\&]|\z))?(?=[#\\&]|\z)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Hardware();

    public static bool IsGarmin(string id) =>
        Hardware().Match(id).Groups[1].Value.Equals("091E",StringComparison.OrdinalIgnoreCase);

    public static string? ProductId(string id) => Hardware().Match(id).Groups[2] is { Success: true } pid
        ? pid.Value.ToUpperInvariant() : null;

    public static uint? Id(string? value, char prefix) =>
        value is { Length: >= 2 and <= 9 } && value[0] == prefix && value.AsSpan(1).IndexOfAnyExcept("0123456789abcdefABCDEF") < 0 &&
        uint.TryParse(value.AsSpan(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var id)
            ? id : null;

    // Skip strings in place. In particular, never decode the unit serial.
    private ref struct Dataset(ReadOnlySpan<byte> bytes)
    {
        private ReadOnlySpan<byte> remaining = bytes;
        public ReadOnlySpan<byte> Take(int n)
        {
            if ((uint)n > remaining.Length) throw new InvalidDataException("Truncated MTP dataset.");
            var value = remaining[..n];
            remaining = remaining[n..];
            return value;
        }
        public void SkipString() => Take(Take(1)[0] * 2);
        public int Count(int stride)
        {
            uint count = BinaryPrimitives.ReadUInt32LittleEndian(Take(4));
            if (count > 1_048_576 || count > remaining.Length / stride)
                throw new InvalidDataException("Malformed MTP array.");
            return (int)count;
        }
    }

    public static ushort[] Operations(ReadOnlySpan<byte> bytes)
    {
        var data = new Dataset(bytes);
        data.Take(8);
        data.SkipString();
        data.Take(2);
        int count = data.Count(2);
        if (count > 65536) throw new InvalidDataException("Malformed operation count.");
        var codes = new ushort[count];
        for (int i = 0; i < count; i++) codes[i] = BinaryPrimitives.ReadUInt16LittleEndian(data.Take(2));
        for (int i = 0; i < 4; i++) data.Take(data.Count(2) * 2);
        for (int i = 0; i < 4; i++) data.SkipString();
        return codes;
    }

    public static uint[] Handles(ReadOnlySpan<byte> bytes)
    {
        var data = new Dataset(bytes);
        int count = data.Count(4);
        var ids = new uint[count];
        for (int i = 0; i < count; i++) ids[i] = BinaryPrimitives.ReadUInt32LittleEndian(data.Take(4));
        return ids;
    }

    // The watch's own ObjectInfo dataset, for hidden objects that Windows does not describe.
    public static MtpObject? Object(uint handle, ReadOnlySpan<byte> bytes)
    {
        try
        {
            var data = new Dataset(bytes);
            var fields = data.Take(52);
            string name = Encoding.Unicode.GetString(data.Take(data.Take(1)[0] * 2));
            if (name.EndsWith('\0')) name = name[..^1];
            bool folder = BinaryPrimitives.ReadUInt16LittleEndian(fields[4..]) == 0x3001;
            uint size = BinaryPrimitives.ReadUInt32LittleEndian(fields[8..]);
            return new MtpObject(handle,BinaryPrimitives.ReadUInt32LittleEndian(fields),
                BinaryPrimitives.ReadUInt32LittleEndian(fields[38..]),name,folder,
                folder || size == uint.MaxValue ? null : size);
        }
        catch (InvalidDataException) { return null; }
    }

    public static bool? Protection(ReadOnlySpan<byte> bytes)
    {
        try
        {
            var data = new Dataset(bytes);
            data.Take(52);
            for (int i = 0; i < 4; i++) data.SkipString();
            return BinaryPrimitives.ReadUInt16LittleEndian(bytes[6..]) != 0;
        }
        catch (InvalidDataException) { return null; }
    }
}
