using System.Buffers.Binary;
using System.Text;
using GarminInspect.Core;

namespace GarminInspect.Tests;

public class FontTests
{
    internal static byte[] Bitmap(ushort flags = 3, int extraBytes = 0, bool empty = false, bool large = false)
    {
        (int Start, int End)[] ranges = large ? [(32,32)] : [(32,126), (0x400,0x4ff), (0x531,0x58f),
            (0x10a0,0x10ff), (0x1c90,0x1cb0), (0x1f600,0x1f600)];
        int index = 52 + 12 * ranges.Length;
        int count = 1 + ranges.Sum(r => r.End - r.Start + 1);
        int bitmap = index + 4 * count;
        ushort height = large ? ushort.MaxValue : (ushort)27;
        int[] entries = new int[count];
        int pixels = 0;
        for (int i = 0; i < count; i++)
        {
            int width = large ? 241 : (i % 3) switch { 0 => 9, 1 => 5, _ => 4 };
            entries[i] = (width << 24) | pixels;
            if (!empty) pixels += flags switch
            {
                0x0003 => ((width + 7) / 8) * height,
                0x0403 => ((width + 3) / 4) * height,
                0x0603 => 1 + ((width + 3) / 4) * height,
                0x0C03 => width * height,
                _ => 2
            };
        }
        pixels += extraBytes;
        using var stream = new MemoryStream();
        using var w = new BinaryWriter(stream);
        w.Write((ushort)36);
        w.Write(flags);
        w.Write(bitmap + pixels);
        w.Write(36);
        w.Write(index);
        w.Write(bitmap);
        foreach (ushort word in new ushort[] {32767, height, 24, 0, 2, 1}) w.Write(word);
        w.Write(0x12345678);
        w.Write(12);
        w.Write(index - 36);
        w.Write(0);
        w.Write(ranges.Length);
        int first = 1;
        foreach (var (lo,hi) in ranges)
        {
            w.Write(lo);
            w.Write(hi);
            w.Write(first);
            first += hi - lo + 1;
        }
        foreach (int entry in entries) w.Write(entry);
        var data = new byte[pixels];
        // RLE header: one-bit symbols, escape 1, then literal zero bits.
        if (flags == 0x0603 && !empty)
            foreach (int entry in entries) data[entry & 0xffffff] = 0x41;
        w.Write(data);
        w.Write(Convert.FromHexString("E2AD4EF70100"));
        w.Write((ushort)210);
        w.Write("006-D1234-01\0"u8);
        return stream.ToArray();
    }

    static FontMetadata Parse(byte[] bytes, bool bin = false, int chunk = 7777)
    {
        using var stream = new FontStream(bin, hash: true);
        for (int i = 0; i < bytes.Length; i += chunk)
            stream.Write(bytes, i, Math.Min(chunk, bytes.Length - i));
        return stream.Finish().Metadata;
    }

    [Theory]
    [InlineData(0x0003,"mono1")]
    [InlineData(0x0403,"gray2")]
    [InlineData(0x0603,"gray2_rle")]
    [InlineData(0x0C03,"rgb222_8bpp")]
    [InlineData(0x0203,"unknown")]
    [InlineData(0xFFFF,"unknown")]
    public void BitmapTablesAndFooter(ushort flags, string format)
    {
        var m = Parse(Bitmap(flags), chunk:1);
        Assert.Null(m.Malformed);
        Assert.Equal($"0x{flags:X4}", m.Flags);
        Assert.Equal(format, m.PixelFormat);
        Assert.Equal("validated",m.CoverageBasis);
        Assert.Equal(27, m.Height);
        Assert.Equal(24, m.Baseline);
        Assert.Equal(577, m.GlyphCount);
        Assert.Equal(6, m.RangeCount);
        Assert.Equal("2.10",m.Version);
        Assert.Equal("006-D1234-01",m.PartNumber);
        Assert.Equal(new Coverage(33,33,96,95,95,256), m.Coverage);
    }

    [Fact]
    public void TruncationAtEveryByteIsMalformed()
    {
        var font = Bitmap();
        for (int i = 0; i < font.Length; i++)
            Assert.False(string.IsNullOrEmpty(Parse(font[..i]).Malformed), $"at {i}");
    }

    [Theory]
    [InlineData(0,0)]
    [InlineData(4,-1)]
    [InlineData(8,1)]
    [InlineData(12,-1)]
    [InlineData(16,127)]
    [InlineData(32,0)]
    [InlineData(36,0)]
    [InlineData(40,0)]
    [InlineData(44,1)]
    [InlineData(48,-1)]
    [InlineData(52,300)]
    [InlineData(60,0)]
    [InlineData(64,126)]
    [InlineData(64,10)]
    [InlineData(68,0x110000)]
    [InlineData(124,0xffffff)]
    [InlineData(-21,0)]
    [InlineData(-13,0)]
    public void HostileBitmap(int at, int value)
    {
        var bytes = Bitmap();
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(at >= 0 ? at : bytes.Length + at),value);
        Assert.NotNull(Parse(bytes).Malformed);
    }

    // Fonts over 16 MB cannot use plain 24-bit offsets (the watch holds a 29 MB one). An index
    // we can't explain is reported, but must not hide the ranges and footer that did parse.
    [Fact]
    public void UnexplainedGlyphIndexKeepsCoverageAndFooter()
    {
        var bytes = Bitmap(0x0203);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(124 + 4 * 10),0xffffff);
        var m = Parse(bytes);
        Assert.Equal("Unexplained glyph offset.",m.Malformed);
        Assert.Equal("declared_ranges_only",m.CoverageBasis);
        Assert.Equal(new Coverage(33,33,96,95,95,256),m.Coverage);
        Assert.Equal("2.10",m.Version);
        Assert.Equal("006-D1234-01",m.PartNumber);
    }

    [Fact]
    public void InconsistentIndexCountKeepsCompleteRanges()
    {
        var bytes = Bitmap();
        int pixels = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(16));
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(16),pixels + 4);
        var m = Parse(bytes);
        Assert.NotNull(m.Malformed);
        Assert.Equal("declared_ranges_only",m.CoverageBasis);
        Assert.Equal(new Coverage(33,33,96,95,95,256),m.Coverage);
    }

    [Theory]
    [InlineData(100)]
    [InlineData(123)]
    public void IncompleteRangesNeverReportCoverage(int length)
    {
        var m = Parse(Bitmap()[..length]);
        Assert.NotNull(m.Malformed);
        Assert.Null(m.Coverage);
        Assert.Null(m.CoverageBasis);
    }

    [Theory]
    [InlineData(124)]
    [InlineData(143)]
    [InlineData(-21)]
    public void TruncatedAfterRangesKeepsDeclaredCoverage(int length)
    {
        var bytes = Bitmap();
        var m = Parse(bytes[..(length < 0 ? bytes.Length + length : length)], chunk:7);
        Assert.False(string.IsNullOrEmpty(m.Malformed));
        Assert.Equal("declared_ranges_only",m.CoverageBasis);
        Assert.Equal(new Coverage(33,33,96,95,95,256),m.Coverage);
    }

    [Fact]
    public void UnknownFormatDoesNotInferLengthsFromWidths()
    {
        var m = Parse(Bitmap(0x0203,extraBytes:42));
        Assert.Equal("unknown",m.PixelFormat);
        Assert.Equal("0x0203",m.Flags);
        Assert.Null(m.Malformed);
        Assert.Equal("validated",m.CoverageBasis);
    }

    [Theory]
    [InlineData(0x0003)]
    [InlineData(0x0403)]
    [InlineData(0x0603)]
    [InlineData(0x0C03)]
    public void KnownFormatsRejectEmptyPixelSection(ushort flags)
    {
        var m = Parse(Bitmap(flags,empty:true));
        Assert.Contains("empty",m.Malformed,StringComparison.OrdinalIgnoreCase);
        Assert.Equal("declared_ranges_only",m.CoverageBasis);
        Assert.Equal(33,m.Coverage?.Mkhedruli);
    }

    [Theory]
    [InlineData(0x0003,0)]
    [InlineData(0x0403,8)]
    [InlineData(0x0C03,200)]
    [InlineData(0x0003,576)]
    [InlineData(0x0403,576)]
    [InlineData(0x0C03,576)]
    public void IncorrectGlyphWidthKeepsRangesAndFooter(ushort flags, int glyph)
    {
        var bytes = Bitmap(flags);
        bytes[124 + glyph * 4 + 3] += 8;
        AssertLengthProblem(Parse(bytes,chunk:3));
    }

    private static void AssertLengthProblem(FontMetadata m)
    {
        Assert.False(string.IsNullOrEmpty(m.Malformed));
        Assert.Equal("declared_ranges_only",m.CoverageBasis);
        Assert.Equal(new Coverage(33,33,96,95,95,256),m.Coverage);
        Assert.Equal("006-D1234-01",m.PartNumber);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void MonoAllowsOnlyZeroPaddingAfterLastGlyph(int padding)
    {
        var bytes = Bitmap(extraBytes:padding);
        Assert.Null(Parse(bytes,chunk:1).Malformed);
        bytes[^(21 + padding)] = 1;
        AssertLengthProblem(Parse(bytes,chunk:1));
    }

    [Theory]
    [InlineData(0x0003,4)]
    [InlineData(0x0003,-1)]
    [InlineData(0x0403,1)]
    [InlineData(0x0C03,2)]
    public void RejectIncorrectFinalLength(ushort flags, int extraBytes) =>
        AssertLengthProblem(Parse(Bitmap(flags,extraBytes)));

    [Fact]
    public void MonoRejectsPaddingBetweenGlyphs()
    {
        var bytes = Bitmap(extraBytes:1);
        for (int at = 128; at < 124 + 4 * 577; at += 4)
        {
            int entry = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(at));
            BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(at),entry + 1);
        }
        AssertLengthProblem(Parse(bytes));
    }

    [Fact]
    public void PixelsAreNotBuffered()
    {
        using var stream = new FontStream(false, hash:true);
        // Two large RGB glyphs keep the second offset within 24 bits.
        byte[] bytes = Bitmap(0x0C03,large:true);
        Assert.True(bytes.Length >= 30*1024*1024);
        long before = GC.GetAllocatedBytesForCurrentThread();
        stream.Write(bytes);
        Assert.Null(stream.Finish().Metadata.Malformed);
        Assert.True(GC.GetAllocatedBytesForCurrentThread() - before < 1024*1024);
    }

    // Two Unicode cmap records. Format 4 uses both delta and glyphIdArray,
    // including a missing glyph. Format 12 overlaps one code point.
    internal static byte[] Binary(string signature = "\0\x01\0\0", bool trailer = true, int padding = 0,
        bool xor = true)
    {
        using var stream = new MemoryStream();
        using var w = new BinaryWriter(stream);
        void Words(params ushort[] values)
        {
            foreach (var v in values) w.Write(BinaryPrimitives.ReverseEndianness(v));
        }
        void Dwords(params int[] values)
        {
            foreach (var v in values) w.Write(BinaryPrimitives.ReverseEndianness(v));
        }
        w.Write(Encoding.ASCII.GetBytes(signature));
        Words(1,16,0,0);
        w.Write("cmap"u8);
        Dwords(0,28 + padding,20+46+52);
        w.Write(new byte[padding]);
        Words(0,2,3,1);
        Dwords(20);
        Words(3,10);
        Dwords(66);
        Words(4,46,0,6,4,1,2);
        Words(0x22,0x10d2,0xffff,0);
        Words(0x20,0x10d0,0xffff);
        Words(0,2,1);
        Words(0,4,0,1,0,3);
        Words(12,0);
        Dwords(52,0,3, 0x531,0x534,0, 0x10d2,0x10d3,7, 0x1c90,0x1cb0,15);
        var encoded = stream.ToArray();
        if (xor)
            for (int i = 0; i < encoded.Length; i++) encoded[i] ^= 0x76;
        if (!trailer) return encoded;
        return [.. encoded, 0x89, 0xD2, 0, .. "006-D1234-01\0"u8];
    }

    [Theory]
    [InlineData("\0\x01\0\0",1)]
    [InlineData("true",11)]
    [InlineData("OTTO",131072)]
    public void VerifyXorAndUnionCmaps(string signature, int chunk)
    {
        var m = Parse(Binary(signature,padding:101), true, chunk);
        Assert.Equal("validated",m.CoverageBasis);
        Assert.True(m.Xor76);
        Assert.Equal("present",m.Trailer);
        Assert.Equal("2.10",m.Version);
        Assert.Equal("006-D1234-01",m.PartNumber);
        Assert.Null(m.Malformed);
        Assert.Equal(new Coverage(3,33,3,3,3,0),m.Coverage);
    }

    [Fact]
    public void Cmap4WithoutFormat12()
    {
        byte[] bytes = Binary();
        bytes[30] = 0x76;
        bytes[31] = 0x77;
        Assert.Equal(new Coverage(2,0,2,0,3,0), Parse(bytes,true,3).Coverage);
    }

    [Fact]
    public void Cmap12WithoutFormat4()
    {
        byte[] bytes = Binary();
        bytes[32] = 0x76;
        bytes[33] = 0x77; // ignore non-Unicode platform
        Assert.Equal(new Coverage(2,33,2,3,0,0), Parse(bytes,true,3).Coverage);
    }

    [Fact]
    public void SingleByteCorruptionNeverEscapesTheParser()
    {
        foreach (bool bin in new[] {true,false})
        {
            var font = bin ? Binary() : Bitmap();
            for (int i = 0; i < font.Length; i++)
            {
                font[i] ^= 0xff;
                Parse(font,bin,67);
                font[i] ^= 0xff;
            }
        }
    }

    [Fact]
    public void OptionalTrailerCannotConsumeBytesInsideAnSfntTable()
    {
        var plain = Binary(xor:false);
        // The trailing bytes belong to the declared table, even though they resemble a trailer.
        BinaryPrimitives.WriteInt32BigEndian(plain.AsSpan(24),plain.Length - 28);
        using var ttf = new FontStream(FontContainer.TrueType,hash:false);
        ttf.Write(plain);
        var m = ttf.Finish().Metadata;
        Assert.Equal("absent",m.Trailer);
        Assert.Null(m.PartNumber);
        Assert.Null(m.Malformed);
        Assert.Equal("validated",m.CoverageBasis);

        var binary = Binary();
        BinaryPrimitives.WriteInt32BigEndian(binary.AsSpan(24),(binary.Length - 28) ^ 0x76767676);
        Assert.NotNull(Parse(binary,true).Malformed);
    }

    [Fact]
    public void PlainSfntCannotPassAsGarminBinaryEvenWithTrailer()
    {
        var m = Parse(Binary(xor:false),true,1);
        Assert.False(m.Xor76);
        Assert.Equal("present",m.Trailer);
        Assert.NotNull(m.Malformed);
        Assert.Null(m.Coverage);
        Assert.Null(m.CoverageBasis);
    }

    [Fact]
    public void BinaryRequiresEvidence()
    {
        var m = Parse(Binary("junk"),true);
        Assert.False(m.Xor76);
        Assert.NotNull(m.Malformed);
        m = Parse(Binary(trailer:false),true);
        Assert.True(m.Xor76);
        Assert.Null(m.CoverageBasis);
        Assert.Equal("absent",m.Trailer);
        Assert.NotNull(m.Malformed);
        var bytes = Binary();
        bytes[^1] = 1;
        Assert.Equal("absent",Parse(bytes,true).Trailer);
    }

    [Fact]
    public void BinaryTruncationAndCorruptCountsOrOffsets()
    {
        var font = Binary();
        for (int i = 0; i < font.Length; i++)
            Assert.NotNull(Parse(font[..i],true).Malformed);
        foreach (int at in new[] {4,20,24,30,36,44,50,54,84,98,106,110,114,118})
        {
            var corrupt = Binary();
            corrupt.AsSpan(at,2).Fill(0x89);
            Assert.True(Parse(corrupt,true).Malformed != null, $"offset {at}");
        }
    }
}
