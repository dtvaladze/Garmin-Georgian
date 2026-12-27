using System.Buffers.Binary;
using System.Text;

namespace GarminGeorgian.Core;

// Fixed texts only: they can reach the details the user copies.
public sealed class BitmapFontException(string message) : Exception(message);

// Packed rows, with the leftmost pixel in the lowest two bits. The first glyph of a font has no code point.
public sealed record Glyph(int? CodePoint, int Width, ReadOnlyMemory<byte> Rows);

// Garmin's plain two-bit bitmap font. Same layout and limits as tools/bitmap_font.py.
public sealed class BitmapFont
{
    private const int MaxSize = 32 * 1024 * 1024, MaxPixels = 1 << 24;
    private const int Header = 36, Table = 16, Range = 12, Index = 4, Footer = 21, Ranges = Header + Table;
    private const ushort Flags = 0x0403;
    private const uint Magic = 0x12345678;
    private static ReadOnlySpan<byte> Signature => [0xE2,0xAD,0x4E,0xF7,0x01,0x00];

    private readonly ushort[] opaque;   // Words 1, 4, 5 and 6 of the six at the end of the header.

    public int Height { get; }
    public int Baseline { get; }
    public int Version { get; }         // In hundredths.
    public string Part { get; }
    public IReadOnlyList<Glyph> Glyphs { get; }

    private BitmapFont(int height, int baseline, ushort[] opaque, int version, string part, IReadOnlyList<Glyph> glyphs)
    {
        (Height,Baseline,this.opaque,Version,Part,Glyphs) = (height,baseline,opaque,version,part,glyphs);
        long pixels = 0;
        int previous = -1;
        for (int i = 0; i < glyphs.Count; i++)
        {
            var glyph = glyphs[i];
            if (i == 0) Check(glyph.CodePoint == null,"Invalid missing glyph.");
            else
            {
                Check(glyph.CodePoint is { } cp && ValidRange(cp,cp) && cp > previous,"Invalid order of characters.");
                previous = glyph.CodePoint!.Value;
            }
            CheckRows(glyph.Width,height,glyph.Rows.Span);
            // Offsets have 24 bits, also the one of an empty last glyph.
            Check(pixels < MaxPixels,"Invalid pixel offset.");
            pixels += glyph.Rows.Length;
            Check(pixels <= MaxPixels,"Too many pixels.");
        }
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new BitmapFontException(message);
    }

    private static bool ValidRange(long first, long last) =>
        0 <= first && first <= last && last <= 0x10FFFF && (last < 0xD800 || first > 0xDFFF);

    private static int Stride(int width) => (width + 3) / 4;

    private static void CheckRows(int width, int height, ReadOnlySpan<byte> rows)
    {
        Check(width is >= 0 and <= 255 && rows.Length == Stride(width) * height,"Invalid pixel size.");
        if (width % 4 == 0) return;
        // Only the last byte of each row can contain padding.
        for (int i = Stride(width) - 1; i < rows.Length; i += Stride(width))
            Check(rows[i] < 1 << (2 * (width % 4)),"Invalid row padding.");
    }

    public static BitmapFont Parse(byte[] data)
    {
        Check(data.Length is >= Ranges + Index + Footer and <= MaxSize,"Invalid file size.");
        ushort U16(long at) => BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan((int)at));
        uint U32(long at) => BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan((int)at));

        Check(U16(0) == Header && U32(8) == Header && U32(32) == Magic,"Invalid header.");
        Check(U16(2) == Flags,"Invalid flags.");
        long end = U32(4), index = U32(12), pixels = U32(16);
        int height = U16(22), baseline = U16(24);
        Check(height is >= 1 and <= 255 && baseline <= height,"Invalid height or baseline.");
        Check(end + Footer == data.Length && Ranges <= index && index <= pixels && pixels <= end && end - pixels <= MaxPixels,
            "Invalid table offsets.");

        Check(data.AsSpan((int)end,Signature.Length).SequenceEqual(Signature) && data[^1] == 0,"Invalid footer.");
        var part = data.AsSpan((int)end + 8,12);
        foreach (byte b in part) Check(b is >= 32 and <= 126,"Invalid part number.");

        long count = U32(Header + 12);
        Check(U32(Header) == Range && U32(Header + 8) == 0 && U32(Header + 4) == Table + count * Range && index == Ranges + count * Range,
            "Invalid range table.");
        List<int?> characters = [null];
        long previous = -2;   // Allows U+0000 and still requires a gap between ranges.
        for (long at = Ranges; at < index; at += Range)
        {
            long first = U32(at), last = U32(at + 4);
            Check(ValidRange(first,last) && first > previous + 1 && U32(at + 8) == characters.Count,"Invalid character range.");
            Check(index + (characters.Count + last - first + 1) * Index <= pixels,"Character index too short.");
            for (long cp = first; cp <= last; cp++) characters.Add((int)cp);
            previous = last;
        }
        Check(index + (long)characters.Count * Index == pixels,"Invalid character index.");

        var glyphs = new Glyph[characters.Count];
        long start = pixels;
        for (int i = 0; i < glyphs.Length; i++)
        {
            uint entry = U32(index + (long)i * Index);
            int width = (int)(entry >> 24), size = Stride(width) * height;
            Check((entry & 0xFFFFFF) == start - pixels && start + size <= end,"Invalid pixel offset.");
            glyphs[i] = new(characters[i],width,data.AsMemory((int)start,size));
            start += size;
        }
        Check(start == end,"Invalid end of pixels.");
        return new(height,baseline,[U16(20),U16(26),U16(28),U16(30)],U16(end + 6),Encoding.ASCII.GetString(part),glyphs);
    }

    public byte[] Serialize()
    {
        List<(int First,int Last,int Glyph)> ranges = [];
        for (int i = 1; i < Glyphs.Count; i++)
        {
            int cp = Glyphs[i].CodePoint!.Value;
            if (ranges.Count > 0 && ranges[^1].Last == cp - 1) ranges[^1] = ranges[^1] with { Last = cp };
            else ranges.Add((cp,cp,i));
        }
        int table = Table + ranges.Count * Range, index = Header + table, pixels = index + Glyphs.Count * Index;
        int end = pixels + Glyphs.Sum(g => g.Rows.Length);
        Check(end + Footer <= MaxSize,"Invalid file size.");

        byte[] data = new byte[end + Footer];
        void U16(int at, int value) => BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(at),(ushort)value);
        void U32(int at, uint value) => BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(at),value);

        U16(0,Header); U16(2,Flags); U32(4,(uint)end); U32(8,Header); U32(12,(uint)index); U32(16,(uint)pixels);
        U16(20,opaque[0]); U16(22,Height); U16(24,Baseline); U16(26,opaque[1]); U16(28,opaque[2]); U16(30,opaque[3]);
        U32(32,Magic);
        U32(Header,Range); U32(Header + 4,(uint)table); U32(Header + 12,(uint)ranges.Count);
        for (int i = 0; i < ranges.Count; i++)
        {
            U32(Ranges + i * Range,(uint)ranges[i].First);
            U32(Ranges + i * Range + 4,(uint)ranges[i].Last);
            U32(Ranges + i * Range + 8,(uint)ranges[i].Glyph);
        }
        int start = pixels;
        for (int i = 0; i < Glyphs.Count; i++)
        {
            U32(index + i * Index,(uint)Glyphs[i].Width << 24 | (uint)(start - pixels));
            Glyphs[i].Rows.Span.CopyTo(data.AsSpan(start));
            start += Glyphs[i].Rows.Length;
        }
        Signature.CopyTo(data.AsSpan(end));
        U16(end + 6,Version);
        Encoding.ASCII.GetBytes(Part,data.AsSpan(end + 8));
        return data;
    }

    private BitmapFont Copy(IEnumerable<Glyph> characters) =>
        new(Height,Baseline,opaque,Version,Part,[Glyphs[0],.. characters.OrderBy(g => g.CodePoint)]);

    // The constructor refuses duplicates, because the order must be strictly increasing.
    public BitmapFont With(IEnumerable<Glyph> added) => Copy(Glyphs.Skip(1).Concat(added));

    public BitmapFont Without(IReadOnlySet<int> codePoints)
    {
        var kept = Glyphs.Skip(1).Where(g => !codePoints.Contains(g.CodePoint!.Value)).ToArray();
        Check(kept.Length + codePoints.Count + 1 == Glyphs.Count,"A character to remove is missing.");
        return Copy(kept);
    }
}
