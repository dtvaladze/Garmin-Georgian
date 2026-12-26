using static System.Buffers.Binary.BinaryPrimitives;

namespace GarminInspect.Core;

internal sealed class SfntReader : MetadataReader
{
    private const uint XorMask = 0x76767676;
    private readonly bool requireGarmin;
    private uint mask;
    private readonly byte[] tail = new byte[16];
    private long requiredLength;
    private int directorySize;
    private enum Stage { Signature, Header, Directory, Cmap }
    private Stage stage;

    public SfntReader(bool requireGarmin) : base(4)
    {
        this.requireGarmin = requireGarmin;
        Result.Xor76 = false;
        Result.Trailer = "absent";
    }

    private static bool IsSfnt(uint signature) => signature is 0x00010000 or 0x74727565 or 0x4F54544F;

    public override void Feed(long position, ReadOnlySpan<byte> bytes)
    {
        // Trailer is plain, independent of whether the sfnt bytes are valid.
        int n = Math.Min(bytes.Length,tail.Length);
        tail.AsSpan(n).CopyTo(tail);
        bytes[^n..].CopyTo(tail.AsSpan(tail.Length - n));
        base.Feed(position,bytes);
    }

    protected override void Process(ReadOnlySpan<byte> bytes)
    {
        if (stage == Stage.Signature)
        {
            uint signature = ReadUInt32BigEndian(bytes);
            if (IsSfnt(signature ^ XorMask))
            {
                mask = XorMask;
                Result.Xor76 = true;
            }
            else if (requireGarmin) throw new DeviceDataException("No XOR-76 sfnt signature.");
            else if (!IsSfnt(signature)) throw new DeviceDataException("Invalid sfnt signature.");
            Next(4,8);
        }
        else if (stage == Stage.Header)
        {
            int count = Word(bytes,0);
            if (count is 0 or > 4096) throw new DeviceDataException("Invalid sfnt table count.");
            directorySize = count * 16;
            Next(12,directorySize);
        }
        else if (stage == Stage.Directory)
        {
            long cmapOffset = 0, cmapLength = 0;
            for (int i = 0; i < bytes.Length; i += 16)
            {
                long start = ReadUInt32BigEndian(bytes[(i+8)..]) ^ mask;
                long length = ReadUInt32BigEndian(bytes[(i+12)..]) ^ mask;
                if (start + length > FontStream.Limit || (length > 0 && start < 12 + directorySize))
                    throw new DeviceDataException("Invalid sfnt table bounds.");
                requiredLength = Math.Max(requiredLength,start + length);
                if ((ReadUInt32BigEndian(bytes[i..]) ^ mask) != 0x636D6170) continue;
                if (cmapOffset != 0) throw new DeviceDataException("Duplicate cmap.");
                (cmapOffset,cmapLength) = (start,length);
            }
            if (cmapLength is < 4 or > 8 * 1024 * 1024)
                throw new DeviceDataException("Missing or oversized cmap.");
            Next(cmapOffset,(int)cmapLength);
        }
        else
        {
            ReadCmap(bytes);
            Next(0,0);
        }
        stage++;
    }

    protected override void CheckLength(long length)
    {
        if (requiredLength > length) Result.Malformed ??= "Truncated sfnt table.";
        // A trailer must be outside all declared tables.
        if (length - requiredLength >= tail.Length && tail[0] == 0x89 && tail[^1] == 0 &&
            Part(tail.AsSpan(3,12)) is { } part)
        {
            Result.Trailer = "present";
            Result.PartNumber = part;
            Result.Version = FontNames.Version(ReadUInt16LittleEndian(tail.AsSpan(1)));
        }
        else if (requireGarmin)
        {
            Result.Malformed ??= "Missing or invalid Garmin trailer.";
        }
    }

    // Decode only individual table fields after verifying the sfnt signature.
    private int Word(ReadOnlySpan<byte> table, int at) =>
        ReadUInt16BigEndian(table[at..]) ^ (ushort)mask;

    private int Dword(ReadOnlySpan<byte> table, int at)
    {
        uint value = ReadUInt32BigEndian(table[at..]) ^ mask;
        if (value > int.MaxValue) throw new DeviceDataException("Invalid cmap field.");
        return (int)value;
    }

    private void ReadCmap(ReadOnlySpan<byte> table)
    {
        int count = Word(table,2);
        int minOffset = 4 + count * 8;
        if (Word(table,0) != 0 || count > 256 || minOffset > table.Length)
            throw new DeviceDataException("Malformed cmap header.");

        HashSet<int> seen = [];
        int parsed = 0, budget = table.Length;
        for (int i = 4; i < minOffset; i += 8)
        {
            int platform = Word(table,i), encoding = Word(table,i+2);
            if (platform != 0 && !(platform == 3 && encoding is 1 or 10)) continue;
            int offset = Dword(table,i+4);
            if (offset < minOffset || offset > table.Length - 2)
                throw new DeviceDataException("Invalid cmap offset.");
            if (!seen.Add(offset)) continue;
            var sub = table[offset..];
            int format = Word(sub,0);
            if (format is not (4 or 12)) continue;
            if (sub.Length < 16) throw new DeviceDataException("Truncated cmap subtable.");
            int size = format == 4 ? Word(sub,2) : Dword(sub,4);
            if (size < 16 || size > sub.Length || size > budget)
                throw new DeviceDataException("Invalid cmap subtable length.");
            budget -= size;
            if (format == 4) Format4(sub[..size]);
            else Format12(sub[..size]);
            parsed++;
        }
        if (parsed == 0) throw new DeviceDataException("No Unicode cmap format 4 or 12.");
    }

    private void Format12(ReadOnlySpan<byte> table)
    {
        int groups = Dword(table,12);
        if (Word(table,2) != 0 || 16L + 12L * groups != table.Length)
            throw new DeviceDataException("Invalid format 12 group count.");
        int previous = -1;
        for (int i = 16; i < table.Length; i += 12)
        {
            int start = Dword(table,i), end = Dword(table,i+4), glyph = Dword(table,i+8);
            if (start <= previous || end < start || end > 0x10FFFF || glyph + (long)end - start > 65535)
                throw new DeviceDataException("Invalid format 12 group.");
            Map.Add(start + (glyph == 0 ? 1 : 0),end);
            previous = end;
        }
    }

    private void Format4(ReadOnlySpan<byte> table)
    {
        int stride = Word(table,6); // segCountX2, also the byte length of each array
        int glyphArray = 16 + 4 * stride;
        if (stride == 0 || stride % 2 != 0 || glyphArray > table.Length || table.Length % 2 != 0 ||
            Word(table,14 + stride) != 0)
            throw new DeviceDataException("Invalid format 4 segment count.");
        int previous = -1;
        for (int i = 0; i < stride; i += 2)
        {
            int end = Word(table,14+i), start = Word(table,16+stride+i);
            int delta = Word(table,16+2*stride+i);
            int at = 16+3*stride+i, offset = Word(table,at);
            if (start > end || start <= previous || offset % 2 != 0 ||
                (offset != 0 && (at+offset < glyphArray || at+offset+2*(end-start) > table.Length-2)))
                throw new DeviceDataException("Invalid format 4 segment or glyph offset.");
            for (int cp = start; cp <= end && cp <= 0x1CB0; cp++)
            {
                int glyph = offset == 0 ? cp : Word(table,at+offset+2*(cp-start));
                if ((offset == 0 || glyph != 0) && ((glyph + delta) & 0xffff) != 0) Map.Add(cp,cp);
            }
            previous = end;
        }
        if (previous != 0xffff) throw new DeviceDataException("Missing format 4 sentinel.");
    }
}
