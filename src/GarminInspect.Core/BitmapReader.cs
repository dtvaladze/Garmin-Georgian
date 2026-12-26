using static System.Buffers.Binary.BinaryPrimitives;

namespace GarminInspect.Core;

// Container and index layout adapted from garmin-instinct-armenian's codec.py
// and GarminFenix6XArmenianAlphabet's docs/font-format.md (MIT).
internal sealed class BitmapReader() : MetadataReader(36)
{
    private uint end, index, pixels, previousOffset, expectedOffset, pixelsPerByte;
    private int ranges, glyphs, nextGlyph = 1, previous = -1;
    private long cursor;
    private string? indexProblem;

    protected override void Process(ReadOnlySpan<byte> bytes)
    {
        switch (bytes.Length)
        {
            case 36:
                Header(bytes);
                break;
            case 16:
                RangeHeader(bytes);
                break;
            case 12:
                Range(bytes);
                break;
            case 4:
                Glyph(ReadUInt32LittleEndian(bytes));
                break;
            case 1 or 2 or 3:
                if (bytes.ContainsAnyExcept((byte)0)) indexProblem ??= "Nonzero bitmap padding.";
                Next(end,21);
                break;
            case 21:
                if (!bytes[..6].SequenceEqual((ReadOnlySpan<byte>)[0xe2,0xad,0x4e,0xf7,1,0]) || bytes[20] != 0
                    || Part(bytes[8..20]) is not { } part)
                    throw new DeviceDataException("Invalid bitmap footer.");
                Result.PartNumber = part;
                Result.Version = FontNames.Version(ReadUInt16LittleEndian(bytes[6..]));
                Next(0,0);
                break;
        }
    }

    private void Header(ReadOnlySpan<byte> bytes)
    {
        if (ReadUInt16LittleEndian(bytes) != 36 || ReadUInt32LittleEndian(bytes[32..]) != 0x12345678)
            throw new DeviceDataException("Invalid bitmap header.");
        ushort flags = ReadUInt16LittleEndian(bytes[2..]);
        Result.Flags = $"0x{flags:X4}";
        (Result.PixelFormat,pixelsPerByte) = flags switch
        {
            0x0003 => ("mono1",8u),
            0x0403 => ("gray2",4u),
            0x0603 => ("gray2_rle",0u),
            0x0C03 => ("rgb222_8bpp",1u),
            _ => ("unknown",0u)
        };
        Result.Height = ReadUInt16LittleEndian(bytes[22..]);
        Result.Baseline = ReadUInt16LittleEndian(bytes[24..]);
        end = ReadUInt32LittleEndian(bytes[4..]);
        uint start = ReadUInt32LittleEndian(bytes[8..]);
        index = ReadUInt32LittleEndian(bytes[12..]);
        pixels = ReadUInt32LittleEndian(bytes[16..]);
        if (Result.Height == 0 || start != 36 || index < 52 || pixels <= index || pixels > end ||
            end > FontStream.Limit - 21 || (pixels - index) % 4 != 0)
            throw new DeviceDataException("Invalid bitmap section bounds.");
        Result.GlyphCount = (int)(pixels - index) / 4;
        if (pixels == end && Result.PixelFormat != "unknown") indexProblem = "Empty pixel section.";
        Next(start,16);
    }

    private void RangeHeader(ReadOnlySpan<byte> bytes)
    {
        uint count = ReadUInt32LittleEndian(bytes[12..]);
        if (ReadUInt32LittleEndian(bytes) != 12 || ReadUInt32LittleEndian(bytes[4..]) != index - 36 ||
            ReadUInt32LittleEndian(bytes[8..]) != 0 || count > 0x110000 || 52L + 12L * count != index)
            throw new DeviceDataException("Invalid range table.");
        Result.RangeCount = (int)count;
        cursor = 52;
        NextEntry();
    }

    private void Range(ReadOnlySpan<byte> bytes)
    {
        uint first = ReadUInt32LittleEndian(bytes);
        uint last = ReadUInt32LittleEndian(bytes[4..]);
        uint glyph = ReadUInt32LittleEndian(bytes[8..]);
        if (first <= previous || last < first || last > 0x10FFFF || glyph != nextGlyph)
            throw new DeviceDataException("Unsorted, overlapping or invalid range.");
        Map.Add((int)first,(int)last);
        previous = (int)last;
        nextGlyph += (int)(last - first + 1);
        cursor += 12;
        ranges++;
        NextEntry();
    }

    private void NextEntry()
    {
        if (ranges < Result.RangeCount) Next(cursor,12);
        else
        {
            // From here on the complete range table is useful even if the index or footer fails.
            Result.Coverage = Map.Counts();
            if (nextGlyph != Result.GlyphCount) throw new DeviceDataException("Inconsistent glyph count.");
            Next(index,4);
        }
    }

    private void Glyph(uint entry)
    {
        uint offset = entry & 0xFFFFFF, width = entry >> 24;
        uint size = end - pixels;
        // Defer index errors so that the independent footer still gets parsed.
        if ((glyphs == 0 && offset != 0) || offset < previousOffset || offset > size)
            indexProblem ??= "Unexplained glyph offset.";
        previousOffset = offset;

        // Each offset ends the previous glyph. RLE and unknown formats have no fixed stride.
        if (pixelsPerByte != 0)
        {
            if (offset != expectedOffset) indexProblem ??= "Incorrect glyph byte length.";
            uint rowBytes = (width + pixelsPerByte - 1) / pixelsPerByte;
            expectedOffset = offset + rowBytes * (uint)Result.Height!.Value;
        }
        cursor += 4;
        if (++glyphs < Result.GlyphCount)
        {
            Next(cursor,4);
            return;
        }

        if (pixelsPerByte != 0 && expectedOffset != size)
        {
            // Skip the pixels. Only monochrome fonts may have up to three zero fill bytes.
            if (pixelsPerByte == 8 && size > expectedOffset && size - expectedOffset <= 3)
            {
                Next(pixels + expectedOffset,(int)(size - expectedOffset));
                return;
            }
            indexProblem ??= "Incorrect final glyph byte length.";
        }
        Next(end,21);
    }

    protected override void CheckLength(long length)
    {
        if (length != end + 21L) Result.Malformed ??= "Invalid bitmap length.";
        Result.Malformed ??= indexProblem;
    }
}
