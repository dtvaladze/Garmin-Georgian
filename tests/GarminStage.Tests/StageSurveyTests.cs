using GarminInspect.Core;
using GarminStage.Core;
using static GarminStage.Tests.FakeWatch;

namespace GarminStage.Tests;

public class StageSurveyTests
{
    private readonly FakeWatch watch = new();

    private StageSurvey Read()
    {
        using var source = watch.OpenRead();
        return StageSurvey.Read(source,Targets);
    }

    [Fact]
    public void AnotherModelNeedsOnlyTolerantDiscoveryAndTheManifest()
    {
        watch.Manifest("006-B9999-00","1705");
        watch.ExtraHidden = true;
        watch.Put(Waiting,Name,Build);
        var survey = Read();
        Assert.Equal("006-B9999-00",survey.ModelPart);
        Assert.Equal("17.05",survey.Software);
        Assert.False(survey.RightModel);
        Assert.Equal(5,survey.FontCount);
        Assert.Empty(survey.Parts);
        Assert.Equal([Xml],watch.Reads);
    }

    [Fact]
    public void AWatchWithoutAManifestDoesNotAuthorizeAnyFontRead()
    {
        watch.Objects.Remove(Xml);
        var survey = Read();
        Assert.False(survey.RightModel);
        Assert.Null(survey.ModelPart);
        Assert.Null(survey.Software);
        Assert.Equal(4,survey.FontCount);
        Assert.Empty(survey.Parts);
        Assert.Empty(watch.Reads);
    }

    [Fact]
    public void ReadOnlyTargetFilesAndKeepTheCallersSessionOpen()
    {
        watch.Manifest(software:"1705");
        watch.Put(Waiting,Name,Build);
        watch.Put(9,SecondPart + ".tmp",SecondBuild,true);
        using var source = watch.OpenRead();
        var survey = StageSurvey.Read(source,Targets);
        Assert.True(survey.RightModel);
        Assert.Equal(Target.ModelPart,survey.ModelPart);
        Assert.Equal("SECRET",survey.ModelName);
        Assert.Equal("17.05",survey.Software);
        Assert.Equal(watch.Free,survey.FreeBytes);
        Assert.Equal(6,survey.FontCount);
        Assert.Equal(0,survey.OtherWaiting);
        Assert.Equal(Targets,survey.Parts.Select(p => p.Target));
        var first = Assert.Single(survey.Parts[0].Imported);
        Assert.Equal(Part + ".fnt",first.Name);
        Assert.True(first.ReadOnly);
        Assert.Equal(Original,first.Content);
        var waiting = Assert.Single(survey.Parts[0].Waiting);
        Assert.Equal(Name,waiting.Name);
        Assert.False(waiting.ReadOnly);
        Assert.Equal(Build,waiting.Content);
        Assert.Equal(SecondOriginal,Assert.Single(survey.Parts[1].Imported).Content);
        var hidden = Assert.Single(survey.Parts[1].Waiting);
        Assert.True(hidden.ReadOnly);
        Assert.Equal(SecondBuild,hidden.Content);
        Assert.All(watch.Reads,h => Assert.Contains(h,new uint[] { Xml,Imported,Waiting,8,9 }));
        Assert.Equal(["read"],watch.Sessions);
    }

    [Theory]
    [InlineData("D999999.tmp",true)]
    [InlineData("SECRET.TmP",false)]
    public void CountOtherWaitingFilesWithoutReadingThem(string name, bool hidden)
    {
        watch.Put(9,name,[1],hidden);
        if (!hidden) watch.OrdinaryOnly.Add(9);
        watch.Put(10,"D123402.tmp",SecondBuild,parent:Garmin);
        var survey = Read();
        Assert.Equal(1,survey.OtherWaiting);
        Assert.All(survey.Parts,p => Assert.Empty(p.Waiting));
        Assert.DoesNotContain(9u,watch.Reads);
        Assert.DoesNotContain(10u,watch.Reads);
    }

    [Fact]
    public void PreserveMissingDuplicateAndShortNamesForTheCaller()
    {
        watch.Objects.Remove(8);
        watch.Put(9,"D123401.FNT",Build);
        watch.Put(10,"D123401.TMP",Original,true);
        watch.Put(Waiting,Name,Build);
        var survey = Read();
        Assert.Empty(survey.Parts[1].Imported);
        var first = survey.Parts[0];
        Assert.Equal(2,first.Imported.Count);
        Assert.Contains(first.Imported,f => f.Name == "D123401.FNT");
        Assert.Equal(2,first.Waiting.Count);
        Assert.Contains(first.Waiting,f => f.Name == "D123401.TMP");
        Assert.Equal(0,survey.OtherWaiting);
    }

    [Fact]
    public void TheRightModelRequiresCompleteListingsBeforeReadingFonts()
    {
        watch.ExtraHidden = true;
        Assert.Throws<DeviceDataException>(() => Read());
        Assert.Equal([Xml],watch.Reads);
    }

    [Fact]
    public void AChangedModelDuringDiscoveryStopsBeforeReadingAnyFonts()
    {
        watch.Transfer = (h,b) =>
        {
            if (h == Xml) watch.Manifest("006-B9999-00");
            return b;
        };
        Assert.Throws<DeviceDataException>(() => Read());
        Assert.All(watch.Reads,h => Assert.Equal(Xml,h));
    }

    [Fact]
    public void ARefusedProtectionQueryLeavesProtectionUnknown()
    {
        watch.Put(Waiting,Name,Build);
        watch.ProtectionFailure = new UnauthorizedAccessException("SECRET");
        var file = Assert.Single(Read().Parts[0].Waiting);
        Assert.Null(file.ReadOnly);
        Assert.Equal(Build,file.Content);
    }

    [Fact]
    public void ADisconnectDuringAProtectionQueryEndsTheSurvey()
    {
        watch.ProtectionFailure = new IOException("SECRET",unchecked((int)0x8007048F));
        var error = Assert.ThrowsAny<IOException>(() => Read());
        Assert.Equal(Failure.Disconnected,Mtp.Classify(error));
        Assert.DoesNotContain("SECRET",error.Message);
        Assert.DoesNotContain(8u,watch.Reads);
    }

    [Fact]
    public void UnreadableFilesHaveNoContentAndUnknownProtectionStaysUnknown()
    {
        watch.Put(Waiting,Name,Build);
        watch.Free = null;
        watch.ProtectionUnknown = true;
        watch.ReadFailure = h => h switch
        {
            Waiting => new IOException("SECRET"),
            Imported => new UnauthorizedAccessException("SECRET"),
            _ => null
        };
        var survey = Read();
        Assert.Null(survey.FreeBytes);
        Assert.Null(Assert.Single(survey.Parts[0].Imported).Content);
        var waiting = Assert.Single(survey.Parts[0].Waiting);
        Assert.Null(waiting.Content);
        Assert.Null(waiting.ReadOnly);
        Assert.Equal(SecondOriginal,Assert.Single(survey.Parts[1].Imported).Content);
    }

    [Theory]
    [InlineData("disconnect",Imported)]
    [InlineData("disconnect",Waiting)]
    [InlineData("disconnect",Xml)]
    [InlineData("unfinished",Waiting)]
    [InlineData("end of stream",Imported)]
    [InlineData("short",Imported)]
    [InlineData("short",Xml)]
    public void LostConnectionOrUnfinishedTransferEndsTheSurvey(string fault, uint handle)
    {
        watch.Put(Waiting,Name,Build);
        if (fault == "short") watch.Transfer = (h,b) => h == handle ? b[..^1] : b;
        else watch.ReadFailure = h => h != handle ? null : fault switch
        {
            "disconnect" => new IOException("SECRET",unchecked((int)0x8007048F)),
            "unfinished" => new DeviceDataException("SECRET") { WindowsError = 5 },
            _ => new EndOfStreamException("SECRET")
        };
        var error = Assert.ThrowsAny<IOException>(() => Read());
        Assert.DoesNotContain("SECRET",error.Message);
        Assert.Equal(handle,watch.Reads[^1]);
        Assert.Single(watch.Reads,h => h == handle);
    }
}
