using GarminGeorgian.Core;

namespace GarminGeorgian.Tests;

public class BitmapFontTests
{
    public static TheoryData<string> Parts => new(SyntheticFonts.Parts);

    [Theory]
    [MemberData(nameof(Parts))]
    public void ReadsAndWritesTheSameBytes(string part)
    {
        foreach (byte[] data in (byte[][])[SyntheticFonts.Original(part),SyntheticFonts.Georgian(part)])
        {
            var font = BitmapFont.Parse(data);
            Assert.Equal(part,font.Part);
            Assert.Equal(data,font.Serialize());
        }
    }

    [Fact]
    public void ReadsTheFrameAndTheCharacters()
    {
        var font = BitmapFont.Parse(SyntheticFonts.Original(SyntheticFonts.Title));
        Assert.Equal((31,25,220),(font.Height,font.Baseline,font.Version));
        Assert.Equal([null,.. Enumerable.Range('A',26),.. Enumerable.Range('a',26),0xAC00],font.Glyphs.Select(g => g.CodePoint));
        Assert.All(font.Glyphs,g => Assert.Equal((g.Width + 3) / 4 * 31,g.Rows.Length));
    }

    [Fact]
    public void AddingRefusesDuplicatesAndWrongSizes()
    {
        var font = BitmapFont.Parse(SyntheticFonts.Original(SyntheticFonts.Title));
        var rows = new byte[2 * 31];
        Assert.Equal(font.Glyphs.Count + 1,font.With([new(0x10D0,8,rows)]).Glyphs.Count);
        Glyph[][] wrong = [[new('A',8,rows)],[new(0x10D0,8,rows),new(0x10D0,8,rows)],[new(null,8,rows)],[new(0xD800,8,rows)],
            [new(0x110000,8,rows)],[new(-1,8,rows)],[new(0x10D0,9,rows)],[new(0x10D0,256,rows)],
            [new(0x10D0,7,Enumerable.Repeat((byte)255,62).ToArray())]];
        Assert.All(wrong,glyphs => Assert.Throws<BitmapFontException>(() => font.With(glyphs)));
    }

    [Fact]
    public void RemovingNeedsEveryCharacterToBeThere()
    {
        var font = BitmapFont.Parse(SyntheticFonts.Original(SyntheticFonts.Title));
        Assert.DoesNotContain(font.Without(new HashSet<int> { 'B','Q' }).Glyphs,g => g.CodePoint is 'B' or 'Q');
        Assert.Throws<BitmapFontException>(() => font.Without(new HashSet<int> { 'B',0x10D0 }));
    }

    [Fact]
    public void MalformedFontsNeverCrash()
    {
        byte[] good = SyntheticFonts.Georgian(SyntheticFonts.Title);
        for (int length = 0; length < good.Length; length += length < 1200 ? 1 : 97) Check(good[..length]);
        Check([.. good,0]);
        var random = new Random(5);
        for (int i = 0; i < 2000; i++)
        {
            byte[] bad = [.. good];
            int area = i % 2 == 0 ? 1200 : bad.Length;   // Half of the changes hit the header and tables.
            for (int n = random.Next(1,5); n > 0; n--) bad[random.Next(area)] = (byte)random.Next(256);
            Check(bad);
        }

        static void Check(byte[] data)
        {
            BitmapFont font;
            try { font = BitmapFont.Parse(data); }
            catch (BitmapFontException) { return; }
            Assert.Equal(data,font.Serialize());
        }
    }
}
