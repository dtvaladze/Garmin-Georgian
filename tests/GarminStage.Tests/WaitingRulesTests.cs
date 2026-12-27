using GarminStage.Core;
using static GarminStage.Tests.FakeWatch;

namespace GarminStage.Tests;

public class WaitingRulesTests
{
    [Theory]
    [InlineData("original",false,WaitingKind.Original)]
    [InlineData("original",true,WaitingKind.Original)]
    [InlineData("build",false,WaitingKind.Georgian)]
    [InlineData("build",true,WaitingKind.Georgian)]
    [InlineData("one byte",false,WaitingKind.Incomplete)]
    [InlineData("build prefix",false,WaitingKind.Incomplete)]
    [InlineData("original prefix",false,WaitingKind.Incomplete)]
    [InlineData("wrong byte",false,WaitingKind.Foreign)]
    [InlineData("longer",false,WaitingKind.Foreign)]
    [InlineData("empty",false,WaitingKind.Unconfirmed)]
    [InlineData("unreadable",false,WaitingKind.Unconfirmed)]
    [InlineData("other part",false,WaitingKind.Foreign)]
    [InlineData("wrong byte",true,WaitingKind.Unconfirmed)]
    [InlineData("longer",true,WaitingKind.Unconfirmed)]
    [InlineData("empty",true,WaitingKind.Incomplete)]
    [InlineData("unreadable",true,WaitingKind.Unconfirmed)]
    public void ClassifyWaitingContent(string kind, bool interrupted, WaitingKind expected)
    {
        byte[]? content = kind switch
        {
            "original" => Original,
            "build" => Build,
            "one byte" => Build[..1],
            "build prefix" => Build[..^1],
            "original prefix" => Original[..^1],
            "wrong byte" => [.. Build[..^2],0],
            "longer" => [.. Original,0],
            "empty" => [],
            "unreadable" => null,
            _ => SecondBuild
        };
        Assert.Equal(expected,WaitingRules.Classify(Target,Name,content,[Original,Build],interrupted,null));
    }

    [Theory]
    [InlineData(0,0,false,WaitingKind.Unconfirmed)]
    [InlineData(0,0,true,WaitingKind.Incomplete)]
    [InlineData(0,15,true,WaitingKind.Incomplete)]    // The build's size.
    [InlineData(0,18,true,WaitingKind.Incomplete)]    // The original's size.
    [InlineData(0,16,true,WaitingKind.Unconfirmed)]
    [InlineData(4,4,false,WaitingKind.Incomplete)]
    [InlineData(4,15,false,WaitingKind.Unconfirmed)]  // Four equal bytes and a size prove too little without our log.
    [InlineData(4,15,true,WaitingKind.Incomplete)]
    [InlineData(4,18,false,WaitingKind.Unconfirmed)]  // The size of the other file.
    [InlineData(4,999,false,WaitingKind.Unconfirmed)]
    [InlineData(4,3,true,WaitingKind.Unconfirmed)]
    [InlineData(15,15,false,WaitingKind.Georgian)]
    [InlineData(15,18,true,WaitingKind.Unconfirmed)]
    public void TheSizeMustFitTheContent(int length, long size, bool interrupted, WaitingKind expected)
    {
        Assert.Equal((15,18),(Build.Length,Original.Length));
        byte[] content = length == 4 ? [.. "synt"u8] : Build[..length];
        // Both files begin alike, so the four bytes are only ours with a size that fits the known one.
        Assert.Equal(expected,WaitingRules.Classify(Target,Name,content,[Build],interrupted,size));
    }

    // Reading a second watch closes the log entry of the first. A long equal beginning is proof enough without it.
    [Theory]
    [InlineData(65535,WaitingKind.Unconfirmed)]
    [InlineData(65536,WaitingKind.Incomplete)]
    [InlineData(99999,WaitingKind.Incomplete)]
    public void ALongBeginningWithTheAnnouncedSizeNeedsNoLog(int length, WaitingKind expected)
    {
        byte[] build = new byte[100_000];
        new Random(1).NextBytes(build);
        var target = Target with { BuildBytes = build.Length, BuildSha256 = Hash(build) };
        Assert.Equal(expected,WaitingRules.Classify(target,Name,build[..length],[build],false,build.Length));
        byte[] other = build[..length];
        other[^1] ^= 1;
        Assert.Equal(WaitingKind.Unconfirmed,WaitingRules.Classify(target,Name,other,[build],false,build.Length));
    }

    [Theory]
    [InlineData("D123401.tmp")]
    [InlineData(Part + ".TMP")]
    [InlineData(Part + ".fnt")]
    [InlineData(SecondPart + ".tmp")]
    public void EvenAnInterruptionRequiresTheExactName(string name)
    {
        Assert.Equal(WaitingKind.Foreign,WaitingRules.Classify(Target,name,Build,[Build],true,null));
        Assert.Equal(WaitingKind.Foreign,WaitingRules.Classify(Target,name,null,[],true,null));
    }

    [Fact]
    public void OnlyACompleteFileNeedsNoReferenceCopy()
    {
        Assert.Equal(WaitingKind.Original,WaitingRules.Classify(Target,Name,Original,[],false,null));
        Assert.Equal(WaitingKind.Georgian,WaitingRules.Classify(Target,Name,Build,[],false,null));
        Assert.Equal(WaitingKind.Foreign,WaitingRules.Classify(Target,Name,Build[..^1],[],false,null));
        Assert.Equal(WaitingKind.Foreign,WaitingRules.Classify(Target,Name,Build[..^1],[Original],false,null));
    }

    [Fact]
    public void EveryReferenceMustMatchThisTargetInSizeAndHash()
    {
        foreach (byte[] invalid in new[] { Array.Empty<byte>(),Build[..^1],SecondBuild,new byte[Original.Length] })
        {
            Assert.Throws<ArgumentException>(() => WaitingRules.Classify(Target,Name,Build,[Build,invalid],false,null));
            Assert.Throws<ArgumentException>(() => WaitingRules.Classify(Target,Name,null,[invalid],true,null));
            Assert.Throws<ArgumentException>(() => WaitingRules.Classify(Target,"SECRET",Original,[invalid],false,null));
        }
        var inconsistent = Target with { OriginalBytes = Original.Length + 1 };
        Assert.Throws<ArgumentException>(() => WaitingRules.Classify(inconsistent,Name,Build,[Original],false,null));
        Assert.Equal(WaitingKind.Foreign,WaitingRules.Classify(inconsistent,Name,Original,[],false,null));
    }
}
