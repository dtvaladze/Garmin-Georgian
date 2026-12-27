using System.Buffers.Binary;
using System.Text;

namespace GarminGeorgian.Core;

// The 67 characters in three sizes, drawn from Noto Sans Georgian by tools/export_letters.py, which also describes the format.
public static class GeorgianLetters
{
    private static readonly IReadOnlyDictionary<string,Glyph[]> Fonts = Load();

    public static IReadOnlySet<int> CodePoints { get; } = Fonts.Values.First().Select(g => g.CodePoint!.Value).ToHashSet();

    public static IReadOnlyList<Glyph> For(string part) =>
        Fonts.TryGetValue(part,out var glyphs) ? glyphs : throw new BitmapFontException("No Georgian letters for this font.");

    private static Dictionary<string,Glyph[]> Load()
    {
        using var stream = typeof(GeorgianLetters).Assembly.GetManifestResourceStream("georgian-letters.dat")!;
        byte[] data = new byte[stream.Length];
        stream.ReadExactly(data);
        if (!data.AsSpan(0,4).SequenceEqual("GGL1"u8)) throw new BitmapFontException("Invalid letter file.");
        int at = 4;
        int U16() => BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan((at += 2) - 2));
        var fonts = new Dictionary<string,Glyph[]>();
        for (int count = U16(); count > 0; count--)
        {
            string part = Encoding.ASCII.GetString(data,at,12);
            at += 12;
            int height = U16();
            U16();   // The baseline is for readers of the file. The letters already stand on it.
            var glyphs = new Glyph[U16()];
            for (int i = 0; i < glyphs.Length; i++)
            {
                int cp = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(at)), width = data[at + 4], size = (width + 3) / 4 * height;
                glyphs[i] = new(cp,width,data.AsMemory(at + 5,size));
                at += 5 + size;
            }
            fonts.Add(part,glyphs);
        }
        return fonts;
    }
}
