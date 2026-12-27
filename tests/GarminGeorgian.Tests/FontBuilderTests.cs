using GarminGeorgian.Core;
using GarminStage.Core;

namespace GarminGeorgian.Tests;

public class FontBuilderTests
{
    public static TheoryData<string> Parts => new(SyntheticFonts.Parts);

    [Theory]
    [MemberData(nameof(Parts))]
    public void SameBytesAsPython(string part) =>
        Assert.Equal(SyntheticFonts.Georgian(part),FontBuilder.Build(SyntheticFonts.Target(part),SyntheticFonts.Original(part)));

    [Theory]
    [MemberData(nameof(Parts))]
    public void RecoverGivesTheOriginalBack(string part) =>
        Assert.Equal(SyntheticFonts.Original(part),FontBuilder.Recover(SyntheticFonts.Target(part),SyntheticFonts.Georgian(part)));

    [Fact]
    public void AnyChangedByteIsRefused()
    {
        var target = SyntheticFonts.Target(SyntheticFonts.Title);
        byte[] original = SyntheticFonts.Original(target.Part), georgian = SyntheticFonts.Georgian(target.Part);
        for (int i = 0; i < 40; i++)
        {
            Assert.Throws<BitmapFontException>(() => FontBuilder.Build(target,Flip(original,i)));
            Assert.Throws<BitmapFontException>(() => FontBuilder.Recover(target,Flip(georgian,i)));
        }
        static byte[] Flip(byte[] data, int i)
        {
            byte[] copy = [.. data];
            copy[(long)i * (data.Length - 1) / 39] ^= 1;
            return copy;
        }
    }

    [Fact]
    public void AResultOtherThanTheProvenOneIsRefused()
    {
        var target = SyntheticFonts.Target(SyntheticFonts.Title);
        var other = target with { BuildSha256 = new string('0',64) };
        Assert.Throws<BitmapFontException>(() => FontBuilder.Build(other,SyntheticFonts.Original(target.Part)));
        other = target with { OriginalSha256 = new string('0',64) };
        Assert.Throws<BitmapFontException>(() => FontBuilder.Recover(other,SyntheticFonts.Georgian(target.Part)));
    }

    [Fact]
    public void LettersExistForTheThreeFontsOnly()
    {
        Assert.Equal(67,GeorgianLetters.CodePoints.Count);
        Assert.All(SyntheticFonts.Parts,part => Assert.Equal(GeorgianLetters.CodePoints.Order(),GeorgianLetters.For(part).Select(g => g.CodePoint!.Value)));
        Assert.Throws<BitmapFontException>(() => GeorgianLetters.For("006-D8945-64"));
    }

    [RealFontFact]
    [Trait("Category","RealFonts")]
    public void TheThreeRealFonts()
    {
        foreach (var target in StageTarget.Approved.Where(t => SyntheticFonts.Parts.Contains(t.Part)))
        {
            byte[] original = File.ReadAllBytes(RealFontFactAttribute.Original(target.Part));
            byte[] georgian = FontBuilder.Build(target,original);
            Assert.Equal(target.BuildSha256,SyntheticFonts.Hash(georgian));
            Assert.Equal(original,FontBuilder.Recover(target,georgian));
        }
    }
}

// Garmin's fonts exist only on the owner's PC.
internal sealed class RealFontFactAttribute : FactAttribute
{
    public static string Original(string part) => Path.Combine(SyntheticFonts.Root().FullName,"work","inspect","20261226-163903","fonts",part + ".fnt");
    public RealFontFactAttribute()
    {
        if (!SyntheticFonts.Parts.All(p => File.Exists(Original(p)))) Skip = "Garmin's fonts are not on this PC.";
    }
}
