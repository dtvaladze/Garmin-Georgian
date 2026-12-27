using GarminInspect.Core;
using GarminStage.Core;
using static GarminStage.Tests.FakeWatch;

namespace GarminStage.Tests;

public class StagerTests
{
    [Fact]
    public void ApprovedTargetsMatchExactlyInOrder()
    {
        var approved = Assert.IsAssignableFrom<IReadOnlyList<StageTarget>>(StageTarget.Approved);
        Assert.Equal([
            new StageTarget("006-B4587-00","16.12","006-D8945-50",
                "afcfb4285c04e55a33a8f778121e977e4baddee3e96d1138ff76b6e5dbb19963",2632608,
                "cf041a8ac4f950cd30481773110c37cf7c029b31aa360082cfc4fd78b29655d0",2644134),
            new StageTarget("006-B4587-00","16.12","006-D8945-13",
                "9e352b5e6643809bc46470b2b5b8d2b581145b5739cc3ddaab4f1c646c3e6763",3652189,
                "a32fc42bd27b299b33afd95ee8846156d6374219b23db2c0095c9143805f1b83",3668477),
            new StageTarget("006-B4587-00","16.12","006-D8945-46",
                "f245b54ddab8d3168497657dd365c8b6252b0d14afc29770f58a399a18c3e5af",5288565,
                "0342d956af12786cb98e372103df1af2882b4d95ee28cc2ee322a12703d71418",5312013)
        ],approved);
        if (approved is IList<StageTarget> list)
            Assert.Throws<NotSupportedException>(() => list[0] = Target);
        if (approved is System.Collections.IList untyped)
            Assert.Throws<NotSupportedException>(() => untyped[1] = Target);
    }

    [Fact]
    public void RehearseBothRestarts()
    {
        var w = new FakeWatch { Free = Build.Length + 16 * 1024 * 1024 };
        var result = w.Run();
        Assert.Equal(StageOutcome.StagedVerified,result.Outcome);
        Assert.Equal(["read","close read","write","close write"],w.Sessions);
        Assert.Equal(1,w.Creates);
        Assert.Equal(0,w.Deletes);
        Assert.Equal(new MtpObject(Waiting,Storage,Ext,Name,false,Build.Length),w.Objects[Waiting]);
        Assert.Equal(Build,w.Data[Waiting]);
        Assert.Equal(Original,w.Data[Imported]);
        Assert.Equal(3,w.Reads.Count(h => h == Imported));
        Assert.Single(w.Reads,h => h == Waiting);
        w.Restart();
        Assert.False(w.Objects.ContainsKey(Waiting));
        Assert.Equal(Target.BuildSha256,Hash(w.Data[Imported]));
        w.Free = Original.Length + 16 * 1024 * 1024;
        using (var source = w.OpenRead())
        {
            Assert.True(source.ReadOnly(Imported));
            Assert.DoesNotContain(Imported,source.Children(Storage,Ext));
            Assert.True(Tool.Check(source,StageStep.Restore,Original).Passed);
        }
        Assert.Equal(StageOutcome.StagedVerified,w.Run(StageStep.Restore).Outcome);
        Assert.Equal(2,w.Creates);
        Assert.Equal(Original,w.Data[Waiting]);
        Assert.Equal(Build,w.Data[Imported]);
        w.Restart();
        Assert.Equal(Target.OriginalSha256,Hash(w.Data[Imported]));
        Assert.False(w.Objects.ContainsKey(Waiting));
        Assert.Equal(0,w.Deletes);
    }

    private static string Refused(FakeWatch w, StageStep step = StageStep.Install, byte[]? file = null,
        bool allowUnexpected = false)
    {
        var result = w.Run(step,file,allowUnexpected);
        Assert.Equal(step == StageStep.Discard ? StageOutcome.NotDeleted : StageOutcome.NotWritten,result.Outcome);
        Assert.DoesNotContain("write",w.Sessions);
        Assert.Equal(0,w.Creates);
        Assert.Equal(0,w.Deletes);
        return result.Message;
    }

    [Theory]
    [InlineData(StageStep.Install)]
    [InlineData(StageStep.Restore)]
    public void WrongLocalSizeOrHash(StageStep step)
    {
        byte[] wanted = step == StageStep.Install ? Build : Original;
        foreach (var file in new[] { wanted[..^1], new byte[wanted.Length] })
        {
            var w = new FakeWatch();
            if (step == StageStep.Restore) w.Put(Imported,Part + ".fnt",Build,true);
            Assert.Contains("local",Refused(w,step,file),StringComparison.OrdinalIgnoreCase);
            Assert.Empty(w.Reads);
        }
    }

    [Theory]
    [InlineData("model")]
    [InlineData("case")]
    [InlineData("software")]
    [InlineData("missing manifest")]
    [InlineData("bad manifest")]
    [InlineData("short manifest")]
    [InlineData("duplicate manifest")]
    [InlineData("missing folder")]
    [InlineData("duplicate folder")]
    [InlineData("nested folder")]
    [InlineData("duplicate root")]
    [InlineData("missing import")]
    [InlineData("wrong folder")]
    [InlineData("duplicate import")]
    [InlineData("short import")]
    [InlineData("wrong size")]
    [InlineData("unreadable")]
    [InlineData("unknown")]
    [InlineData("already installed")]
    [InlineData("unknown space")]
    [InlineData("too little space")]
    [InlineData("vendor unreachable")]
    [InlineData("no vendor")]
    [InlineData("unknown hidden object")]
    [InlineData("unknown visible object")]
    [InlineData("unnamed object")]
    [InlineData("folder collision")]
    public void UnsafeInstallNeverOpensWriter(string change)
    {
        var w = new FakeWatch();
        switch (change)
        {
            case "model": w.Manifest("006-B9999-00"); break;
            case "case": w.Manifest("006-b1234-00"); break;
            case "software": w.Manifest(software:"1613"); break;
            case "missing manifest": w.Objects.Remove(Xml); break;
            case "bad manifest": w.Put(Xml,"GarminDevice.xml","SECRET"u8.ToArray(),parent:Garmin); break;
            case "short manifest": w.Objects[Xml] = w.Objects[Xml] with { Size = 9999 }; break;
            case "duplicate manifest": w.Objects[9] = w.Objects[Xml] with { Handle = 9 }; break;
            case "missing folder": w.Objects.Remove(Ext); break;
            case "duplicate folder": w.Objects[9] = w.Objects[Ext] with { Handle = 9 }; break;
            case "nested folder": w.Objects[Ext] = w.Objects[Ext] with { Parent = 9 }; break;
            case "duplicate root": w.Objects[9] = w.Objects[Garmin] with { Handle = 9 }; break;
            case "missing import": w.Objects.Remove(Imported); break;
            case "wrong folder": w.Objects[Imported] = w.Objects[Imported] with { Parent = Garmin }; break;
            case "duplicate import": w.Put(8,"d123401.FNT",Original); break;
            case "short import": w.Transfer = (h,b) => h == Imported ? b[..^1] : b; break;
            case "wrong size": w.Objects[Imported] = w.Objects[Imported] with { Size = 1 }; break;
            case "unreadable": w.ReadFailure = h => h == Imported ? new IOException("SECRET") : null; break;
            case "unknown": w.Data[Imported] = new byte[Original.Length]; break;
            case "already installed": w.Put(Imported,Part + ".fnt",Build,true); break;
            case "unknown space": w.Free = null; break;
            case "too little space": w.Free = Build.Length + 16 * 1024 * 1024 - 1; break;
            case "vendor unreachable": w.VendorFails = true; break;
            case "no vendor": w.VendorSupported = false; break;
            case "unknown hidden object": w.ExtraHidden = true; break;
            case "unknown visible object": w.ExtraVisible = true; break;
            case "unnamed object": w.Put(8,"",Original,true); break;
            case "folder collision": w.Objects[Waiting] = new(Waiting,Storage,Ext,Name,true,null); break;
        }
        Refused(w);
    }

    [Theory]
    [InlineData("D123401.tmp",true,"original")]
    [InlineData("006-d1234-01.TmP",false,"build")]
    [InlineData("d123401.TMP",false,"other")]
    [InlineData(Name,true,"build")]
    [InlineData(Name,false,"original")]
    public void EitherListingBlocksWaitingFileAndIdentifiesIt(string name, bool hidden, string content)
    {
        var w = new FakeWatch();
        w.Put(Waiting,name,content switch { "build" => Build, "original" => Original, _ => [0] },hidden);
        if (!hidden) w.OrdinaryOnly.Add(Waiting);
        string message = Refused(w);
        Assert.Contains("waiting",message,StringComparison.OrdinalIgnoreCase);
        Assert.Contains(content,message,StringComparison.OrdinalIgnoreCase);
        Assert.Contains(Waiting,w.Reads);
    }

    [Fact]
    public void UnreadableWaitingFileStillBlocksTheOperation()
    {
        var w = new FakeWatch();
        w.Put(Waiting,Name,Build,true);
        w.ReadFailure = h => h == Waiting ? new IOException("SECRET") : null;
        Assert.Contains("waiting file",Refused(w),StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData(StageStep.Install,"D999999.tmp",true)]
    [InlineData(StageStep.Restore,"D999999.tmp",false)]
    [InlineData(StageStep.Install,"SECRET.TmP",false)]
    [InlineData(StageStep.Restore,"SECRET.TMP",true)]
    public void ForeignWaitingFileBlocksInstallAndRestore(StageStep step, string name, bool hidden)
    {
        var w = new FakeWatch();
        if (step == StageStep.Restore) w.Put(Imported,Part + ".fnt",Build,true);
        w.Put(6,name,[7],hidden);
        if (!hidden) w.OrdinaryOnly.Add(6);
        Assert.Contains("waiting file",Refused(w,step),StringComparison.OrdinalIgnoreCase);
        if (step == StageStep.Restore)
            Assert.Contains("waiting file",Refused(w,step,allowUnexpected:true),StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(6u,w.Reads);
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("alias")]
    [InlineData("duplicate")]
    [InlineData("folder")]
    [InlineData("unreadable")]
    [InlineData("unknown")]
    public void OtherImportMustBeUniqueExactAndKnown(string fault)
    {
        var w = new FakeWatch();
        switch (fault)
        {
            case "missing": w.Objects.Remove(8); break;
            case "alias": w.Put(8,"D123402.fnt",SecondOriginal); break;
            case "duplicate": w.Put(9,"D123402.FNT",SecondOriginal); break;
            case "folder": w.Objects[9] = new(9,Storage,Ext,SecondPart + ".fnt",true,null); break;
            case "unreadable": w.ReadFailure = h => h == 8 ? new IOException("SECRET") : null; break;
            case "unknown": w.Data[8][0]++; break;
        }
        Refused(w);
        w.Put(Imported,Part + ".fnt",Build,true);
        Refused(w,StageStep.Restore);
        Assert.Equal(StageOutcome.StagedVerified,w.Run(StageStep.Restore,allowUnexpected:true).Outcome);
    }

    [Fact]
    public void RestoreOverrideStillWorksWithoutAnyImportedFonts()
    {
        var w = new FakeWatch([]);
        w.Objects.Remove(6);
        w.Objects.Remove(7);
        Refused(w,StageStep.Restore);
        var result = w.Run(StageStep.Restore,allowUnexpected:true);
        Unverified(result);
        Assert.Equal(StageReach.Committed,result.Reach);
        Assert.Equal(Original,w.Data[Waiting]);
        w.Restart();
        Assert.Equal([Original],w.ImportedContents());
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(long.MaxValue)]
    public void InvalidRemainingSpaceCannotReduceTheReserve(long remaining)
    {
        var w = new FakeWatch { Free = Build.Length + 16 * 1024 * 1024 - 1 };
        var result = Tool.Run(StageStep.Install,w.OpenRead,w.OpenWrite,Build,context:new([],remaining));
        Assert.Equal((StageOutcome.NotWritten,StageReach.NothingSent),(result.Outcome,result.Reach));
        Assert.DoesNotContain("write",w.Sessions);
    }

    [Fact]
    public void ContextCannotAuthorizeOverwritingTheCurrentPart()
    {
        var w = new FakeWatch();
        w.Put(Waiting,Name,Build);
        var file = new StagedFile(Part,Waiting,Name,Build.Length,Hash(Build));
        var result = Tool.Run(StageStep.Install,w.OpenRead,w.OpenWrite,Build,context:new([file]));
        Assert.Equal((StageOutcome.NotWritten,StageReach.NothingSent),(result.Outcome,result.Reach));
        Assert.DoesNotContain("write",w.Sessions);
        Assert.Equal(0,w.Creates);
    }

    [Theory]
    [InlineData(StageStep.Install,SecondPart + ".tmp",true)]
    [InlineData(StageStep.Install,"d123402.TMP",false)]
    [InlineData(StageStep.Restore,"006-d1234-02.TmP",false)]
    [InlineData(StageStep.Restore,"D123402.tmp",true)]
    public void OtherPartWaitingBlocksStagingWithoutReadingIt(StageStep step, string name, bool hidden)
    {
        var w = new FakeWatch();
        if (step == StageStep.Restore) w.Put(Imported,Part + ".fnt",Build,true);
        w.Put(9,name,SecondBuild,hidden);
        if (!hidden) w.OrdinaryOnly.Add(9);
        string message = Refused(w,step,allowUnexpected:step == StageStep.Restore);
        Assert.Contains("another approved part",message,StringComparison.OrdinalIgnoreCase);
        Assert.Contains("waiting file",message,StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(9u,w.Reads);
        Assert.Equal(SecondBuild,w.Data[9]);
    }

    [Fact]
    public void WaitingThirdPartBlocksFirstEvenWhenSecondIsClear()
    {
        var w = new FakeWatch();
        var third = SecondTarget with { Part = "006-D1234-03" };
        var stager = new Stager(Target,[.. Targets,third]);
        w.Put(9,third.Part + ".tmp",SecondBuild,hidden:true);

        var result = stager.Run(StageStep.Install,w.OpenRead,w.OpenWrite,Build);
        Assert.Equal(StageOutcome.NotWritten,result.Outcome);
        Assert.Contains("another approved part",result.Message,StringComparison.OrdinalIgnoreCase);
        Assert.Equal(["read","close read"],w.Sessions);
        Assert.DoesNotContain(9u,w.Reads);
    }

    [Fact]
    public void DiscardLeavesTheOtherWaitingFileAlone()
    {
        var w = new FakeWatch();
        w.Put(Waiting,Name,Build);
        w.Put(9,SecondPart + ".tmp",SecondBuild);
        Assert.Equal(StageOutcome.Discarded,w.Run(StageStep.Discard).Outcome);
        Assert.Equal(Waiting,w.Deleted?.Handle);
        Assert.DoesNotContain(9u,w.Reads);
        Assert.Equal(SecondBuild,w.Data[9]);
    }

    [Theory]
    [InlineData("empty")]
    [InlineData("prefix")]
    [InlineData("other part")]
    [InlineData("wrong hash")]
    public void DiscardRefusesForeignContent(string content)
    {
        var w = new FakeWatch();
        w.Put(Waiting,Name,content switch
        {
            "empty" => [],
            "prefix" => Build[..^1],
            "other part" => SecondBuild,
            _ => new byte[Build.Length]
        });
        Refused(w,StageStep.Discard);
        Assert.Contains(Waiting,w.Reads);
        Assert.True(w.Objects.ContainsKey(Waiting));
    }

    [Fact]
    public void DiscardChecksOwnershipBeforeProtection()
    {
        var w = new FakeWatch { ProtectionFailure = Fault(true) };
        w.Put(Waiting,Name,[1,2]);
        Assert.Contains("content",Refused(w,StageStep.Discard),StringComparison.OrdinalIgnoreCase);
        Assert.Contains(Waiting,w.Reads);
    }

    [Fact]
    public void DiscardChecksContentsAgainInTheWritingSession()
    {
        var w = new FakeWatch();
        w.Put(Waiting,Name,Build);
        w.OpeningWrite = () => w.Data[Waiting][0]++;
        Assert.Equal(StageOutcome.NotDeleted,w.Run(StageStep.Discard).Outcome);
        Assert.Equal(2,w.Reads.Count(h => h == Waiting));
        Assert.Equal(0,w.Deletes);
    }

    [Fact]
    public void DiscardRemovesAKnownBeginning()
    {
        var w = new FakeWatch();
        w.Put(Waiting,Name,Build[..^1]);
        w.Put(9,"D999999.tmp",[1,2],true);
        var result = Tool.Run(StageStep.Discard,w.OpenRead,w.OpenWrite,context:new([],KnownFiles:[Original,Build]));
        Assert.Equal(StageOutcome.Discarded,result.Outcome);
        Assert.Equal(Waiting,w.Deleted?.Handle);
        Assert.Equal(1,w.Deletes);
        Assert.Equal(0,w.Creates);
        Assert.DoesNotContain(9u,w.Reads);
        Assert.Equal(new byte[] { 1,2 },w.Data[9]);
        Assert.Equal(Original,w.Data[Imported]);
    }

    // After a broken copy the watch may still list the size that was announced.
    [Theory]
    [InlineData(5,false,false)]
    [InlineData(5,true,true)]
    [InlineData(0,true,true)]
    [InlineData(0,false,false)]
    public void AHalfCopyListedWithItsFullSizeCanBeRemoved(int length, bool interrupted, bool removed)
    {
        var w = new FakeWatch();
        w.Put(Waiting,Name,Build[..length]);
        w.Objects[Waiting] = w.Objects[Waiting] with { Size = Build.Length };
        var part = StageSurvey.Read(w.OpenRead(),Targets).Parts[0];
        Assert.Equal(Build[..length],Assert.Single(part.Waiting).Content);
        var result = Tool.Run(StageStep.Discard,w.OpenRead,w.OpenWrite,context:new([],KnownFiles:[Build],Interrupted:interrupted));
        Assert.Equal(removed ? StageOutcome.Discarded : StageOutcome.NotDeleted,result.Outcome);
        Assert.Equal(removed ? 1 : 0,w.Deletes);
    }

    // An interrupted copy is a reason to look closely, never a proof that the file is ours.
    [Theory]
    [InlineData("unreadable")]
    [InlineData("other content")]
    [InlineData("start of a larger file")]
    [InlineData("more than announced")]
    [InlineData("empty, larger announced")]
    [InlineData("whole, other size announced")]
    [InlineData("the watch says larger")]
    [InlineData("the watch knows no size")]
    public void DiscardNeedsProofEvenAfterAnInterruption(string kind)
    {
        foreach (bool interrupted in (bool[])[false,true])
        {
            var w = new FakeWatch();
            w.Put(Waiting,Name,kind switch
            {
                "other content" => [1,2,3], "empty, larger announced" => [], "whole, other size announced" => Build, _ => Build[..4]
            });
            var listed = w.Objects[Waiting];
            switch (kind)
            {
                case "unreadable": w.ReadFailure = h => h == Waiting ? new UnauthorizedAccessException("SECRET") : null; break;
                case "more than announced": w.Objects[Waiting] = listed with { Size = 3 }; break;
                case "the watch says larger": w.WatchSays[Waiting] = listed with { Size = 999 }; break;
                case "the watch knows no size": w.WatchSays[Waiting] = listed with { Size = null }; break;
                case "other content": break;
                default: w.Objects[Waiting] = listed with { Size = 999 }; break;
            }
            var result = Tool.Run(StageStep.Discard,w.OpenRead,w.OpenWrite,context:new([],KnownFiles:[Original,Build],Interrupted:interrupted));
            Assert.Equal(StageOutcome.NotDeleted,result.Outcome);
            Assert.DoesNotContain("SECRET",result.Message);
            Assert.Equal(0,w.Deletes);
        }
    }

    [Theory]
    [InlineData("disconnect")]
    [InlineData("busy")]
    [InlineData("end of stream")]
    [InlineData("unfinished")]
    [InlineData("invalid reference")]
    [InlineData("protected")]
    [InlineData("unknown protection")]
    [InlineData("alias")]
    [InlineData("duplicate")]
    public void InterruptedDoesNotBypassTheOtherDiscardChecks(string fault)
    {
        var w = new FakeWatch();
        w.Put(Waiting,Name,Build);
        var context = new StageContext([],KnownFiles:[Build],Interrupted:true);
        switch (fault)
        {
            case "disconnect": w.ReadFailure = h => h == Waiting ? Fault(true) : null; break;
            case "busy": w.ReadFailure = h => h == Waiting ? new IOException("SECRET",unchecked((int)0x80070020)) : null; break;
            case "end of stream": w.ReadFailure = h => h == Waiting ? new EndOfStreamException("SECRET") : null; break;
            case "unfinished": w.ReadFailure = h => h == Waiting ? new DeviceDataException("SECRET") { WindowsError = 5 } : null; break;
            case "invalid reference": context = context with { KnownFiles = [SecondBuild] }; break;
            case "protected": w.Hidden.Add(Waiting); break;
            case "unknown protection": w.ProtectionUnknown = true; break;
            case "alias": w.Put(Waiting,"D123401.tmp",Build); break;
            case "duplicate": w.Put(9,Name,Build); break;
        }
        var result = Tool.Run(StageStep.Discard,w.OpenRead,w.OpenWrite,context:context);
        Assert.Equal(StageOutcome.NotDeleted,result.Outcome);
        Assert.DoesNotContain("SECRET",result.Message);
        Assert.DoesNotContain("write",w.Sessions);
        Assert.Equal(0,w.Deletes);
    }

    [Theory]
    [InlineData("between sessions")]
    [InlineData("during import check")]
    [InlineData("watch size")]
    public void DiscardRefusesAChangedFileEvenAfterAnInterruption(string when)
    {
        var w = new FakeWatch();
        w.Put(Waiting,Name,Build);
        if (when == "between sessions") w.OpeningWrite = () => w.Data[Waiting][0]++;
        if (when == "watch size") w.WatchSays[Waiting] = w.Objects[Waiting] with { Size = 1 };
        if (when == "during import check") w.Transfer = (h,b) =>
        {
            if (h == Imported && w.Sessions.Contains("write")) w.Data[Waiting][0]++;
            return b;
        };
        var result = Tool.Run(StageStep.Discard,w.OpenRead,w.OpenWrite,context:new([],Interrupted:true));
        Assert.Equal(StageOutcome.NotDeleted,result.Outcome);
        Assert.Equal(0,w.Deletes);
    }

    [Fact]
    public void InvalidRequestsCannotReachTheWriter()
    {
        Refused(new(),(StageStep)99,Build);
        var w = new FakeWatch();
        w.Put(Waiting,Name,Build);
        Refused(w,StageStep.Discard,Build);
        Refused(w,StageStep.Discard,allowUnexpected:true);
    }

    [Fact]
    public void RestoreNeverOverwritesTheOriginalEvenWithOverride()
    {
        foreach (bool allow in new[] { false,true })
            Assert.Contains("nothing to restore",Refused(new(),StageStep.Restore,allowUnexpected:allow),
                StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("unknown")]
    [InlineData("denied")]
    public void RestoreExceptionIsExplicitAndCannotInventAPriorHash(string state)
    {
        var w = new FakeWatch();
        if (state == "missing")
        {
            w.Objects.Remove(Imported);
            w.Objects.Remove(6);
            w.Objects.Remove(7);
        }
        if (state == "unknown") w.Put(Imported,Part + ".fnt",[55],true);
        if (state == "denied") w.ReadFailure = h => h == Imported ? new UnauthorizedAccessException("SECRET") : null;
        Refused(w,StageStep.Restore);
        var result = w.Run(StageStep.Restore,allowUnexpected:true);
        Assert.Equal(1,w.Creates);
        Assert.Equal(Original,w.Data[Waiting]);
        if (state == "unknown") Assert.Equal(StageOutcome.StagedVerified,result.Outcome);
        else Unverified(result);
    }

    [Theory]
    [InlineData("install")]
    [InlineData("duplicate")]
    [InlineData("waiting")]
    [InlineData("disconnect")]
    [InlineData("broken transfer")]
    [InlineData("partial transfer")]
    [InlineData("busy")]
    [InlineData("model")]
    [InlineData("space")]
    [InlineData("folder")]
    public void OverrideCannotBypassOtherChecks(string state)
    {
        var w = new FakeWatch();
        if (state != "install") w.Put(Imported,Part + ".fnt",Build,true);
        switch (state)
        {
            case "duplicate": w.Put(8,Part + ".fnt",Build); break;
            case "waiting": w.Put(Waiting,Name,Build); break;
            case "disconnect": w.ReadFailure = h => h == Imported ? Fault(true) : null; break;
            case "broken transfer": w.ReadFailure = h => h == Imported ?
                new DeviceDataException("SECRET") { WindowsError = 5 } : null; break;
            case "partial transfer": w.Transfer = (h,b) => h == Imported ? b[..^1] : b; break;
            case "busy": w.ReadFailure = h => h == Imported ? new IOException("SECRET",unchecked((int)0x80070020)) : null; break;
            case "model": w.Manifest("006-B1234-02"); break;
            case "space": w.Free = null; break;
            case "folder": w.Objects.Remove(Ext); break;
        }
        Refused(w,state == "install" ? StageStep.Install : StageStep.Restore,allowUnexpected:true);
    }

    [Theory]
    [InlineData("model")]
    [InlineData("space")]
    [InlineData("import")]
    [InlineData("waiting")]
    [InlineData("other part waiting")]
    public void RepeatEverythingInTheWritingSession(string change)
    {
        var w = new FakeWatch();
        w.OpeningWrite = () =>
        {
            switch (change)
            {
                case "model": w.Manifest(software:"1614"); break;
                case "space": w.Free = 0; break;
                case "import": w.Data[Imported] = new byte[Original.Length]; break;
                case "waiting": w.Put(Waiting,"D123401.tmp",Original,true); break;
                case "other part waiting": w.Put(9,SecondPart + ".tmp",SecondBuild,true); break;
            }
        };
        Assert.Equal(StageOutcome.NotWritten,w.Run().Outcome);
        Assert.Equal(["read","close read","write","close write"],w.Sessions);
        Assert.Equal(0,w.Creates);
    }

    [Fact]
    public void RestoreOverrideCannotConcealAChangedImport()
    {
        var w = new FakeWatch();
        w.Objects.Remove(Imported);
        w.OpeningWrite = () => w.Put(Imported,Part + ".fnt",Build,true);
        w.ReadFailure = h => h == Imported ? new UnauthorizedAccessException("SECRET") : null;
        Assert.Equal(StageOutcome.NotWritten,w.Run(StageStep.Restore,allowUnexpected:true).Outcome);
        Assert.Equal(0,w.Creates);
    }

    [Fact]
    public void UseAPrivateCopyOfTheCheckedBytes()
    {
        byte[] bytes = Build.ToArray();
        var w = new FakeWatch { OpeningWrite = () => bytes[0]++ };
        Assert.Equal(StageOutcome.StagedVerified,w.Run(file:bytes).Outcome);
        Assert.Equal(Build,w.Data[Waiting]);
    }

    private static Exception Fault(bool lost) => lost
        ? new IOException("SECRET",unchecked((int)0x8007048F)) : new InvalidOperationException("SECRET");

    private static void Unverified(StageResult result)
    {
        Assert.Equal(StageOutcome.Unverified,result.Outcome);
        Assert.Contains("do not restart or unplug",result.Message,StringComparison.OrdinalIgnoreCase);
        Assert.Contains("ask before the next step",result.Message,StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("read",false)]
    [InlineData("read",true)]
    [InlineData("close read",true)]
    [InlineData("open write",false)]
    [InlineData("open write",true)]
    [InlineData("create",false)]
    [InlineData("create",true)]
    [InlineData("verify",false)]
    [InlineData("verify",true)]
    [InlineData("close write",false)]
    public void FailureBoundaryIsTheCallNotItsReturn(string at, bool lost)
    {
        var w = new FakeWatch();
        switch (at)
        {
            case "read": w.ReadFailure = _ => Fault(lost); break;
            case "close read": w.ClosingRead = () => throw Fault(lost); break;
            case "open write": w.OpeningWrite = () => throw Fault(lost); break;
            case "create": w.OnCreate = () => throw Fault(lost); break;
            case "verify": w.ReadFailure = h => h == Waiting ? Fault(lost) : null; break;
            case "close write": w.ClosingWrite = () => throw Fault(lost); break;
        }
        var result = w.Run();
        if (at is "read" or "close read" or "open write")
        {
            Assert.Equal(StageOutcome.NotWritten,result.Outcome);
            Assert.Equal(0,w.Creates);
            if (at != "open write") Assert.DoesNotContain("write",w.Sessions);
        }
        else
        {
            Unverified(result);
            Assert.Equal(1,w.Creates);
        }
        Assert.Equal(0,w.Deletes);
    }

    [Theory]
    [InlineData("short")]
    [InlineData("corrupt")]
    [InlineData("wrong handle")]
    [InlineData("reused handle")]
    [InlineData("zero handle")]
    [InlineData("wrong name")]
    [InlineData("case")]
    [InlineData("parent")]
    [InlineData("storage")]
    [InlineData("size")]
    [InlineData("folder")]
    [InlineData("watch name")]
    [InlineData("watch size")]
    [InlineData("watch parent")]
    [InlineData("watch gone")]
    [InlineData("import changed")]
    [InlineData("import missing")]
    [InlineData("import truncated")]
    [InlineData("duplicate")]
    [InlineData("other part waiting")]
    public void NoRetryOrCleanupOnBadVerification(string fault)
    {
        var w = new FakeWatch();
        w.OnCreate = () =>
        {
            var file = w.Objects[Waiting];
            switch (fault)
            {
                case "short": w.Transfer = (h,b) => h == Waiting ? b[..^1] : b; break;
                case "corrupt": w.Data[Waiting][0]++; break;
                case "wrong handle": w.Returned = 7; break;
                case "reused handle":
                    w.Objects.Remove(Waiting);
                    w.Put(6,Name,Build);
                    w.Returned = 6;
                    break;
                case "zero handle": w.Returned = 0; break;
                case "wrong name": w.Objects[Waiting] = file with { Name = "SECRET.tmp" }; break;
                case "case": w.Objects[Waiting] = file with { Name = Name.ToUpperInvariant() }; break;
                case "parent": w.Objects[Waiting] = file with { Parent = Garmin }; break;
                case "storage": w.Objects[Waiting] = file with { Storage = 99 }; break;
                case "size": w.Objects[Waiting] = file with { Size = 99 }; break;
                case "watch name": w.WatchSays[Waiting] = file with { Name = "SECRET.tmp" }; break;
                case "watch size": w.WatchSays[Waiting] = file with { Size = null }; break;
                case "watch parent": w.WatchSays[Waiting] = file with { Parent = Garmin }; break;
                case "watch gone": w.AskFailure = Fault(false); break;
                case "folder": w.Objects[Waiting] = file with { IsFolder = true }; break;
                case "import changed": w.Data[Imported][0]++; break;
                case "import missing": w.Objects.Remove(Imported); break;
                case "import truncated": w.Transfer = (h,b) => h == Imported ? b[..^1] : b; break;
                case "duplicate": w.Put(8,"D123401.tmp",Build,true); break;
                case "other part waiting": w.Put(9,SecondPart + ".tmp",SecondBuild); break;
            }
        };
        Unverified(w.Run());
        Assert.Equal(1,w.Creates);
        Assert.Equal(0,w.Deletes);
        if (fault is "wrong handle" or "wrong name" or "parent" or "storage" or "folder")
            Assert.DoesNotContain(Waiting,w.Reads);
    }

    [Fact]
    public void SizeUnknownToWindowsIsTakenFromTheWatch()
    {
        var w = new FakeWatch();
        w.OnCreate = () =>
        {
            w.WatchSays[Waiting] = w.Objects[Waiting];
            w.Objects[Waiting] = w.Objects[Waiting] with { Size = null };
        };
        Assert.Equal(StageOutcome.StagedVerified,w.Run().Outcome);
        Assert.Contains(Waiting,w.Reads);
    }

    [Fact]
    public void AHiddenCopyCanBeDiscardedUnlessItIsReadOnly()
    {
        var w = new FakeWatch();
        w.OnCreate = () => w.Hidden.Add(Waiting);
        w.Writable.Add(Waiting);
        Assert.Equal(StageOutcome.StagedVerified,w.Run().Outcome);
        w.Writable.Clear();
        Assert.Equal(StageOutcome.NotDeleted,w.Run(StageStep.Discard).Outcome);
        Assert.Equal(0,w.Deletes);
        w.Writable.Add(Waiting);
        Assert.Equal(StageOutcome.Discarded,w.Run(StageStep.Discard).Outcome);
        Assert.False(w.Objects.ContainsKey(Waiting));
    }

    [Fact]
    public void AnInterruptedReadIsNotAnUnreadableFont()
    {
        var w = new FakeWatch { ReadFailure = h => h == Imported ? new EndOfStreamException() : null };
        w.Data[Imported] = Build;
        Assert.Equal(StageOutcome.NotWritten,w.Run(StageStep.Restore,allowUnexpected:true).Outcome);
        Assert.Equal(0,w.Creates);
    }

    [Fact]
    public void DiscardChecksProtectionAgainRightBeforeDeleting()
    {
        var w = new FakeWatch();
        w.Put(Waiting,Name,Build);
        // Change protection after the writing session's first protection check.
        w.Transfer = (h,b) =>
        {
            if (h == Imported && w.Sessions.Contains("write")) w.Hidden.Add(Waiting);
            return b;
        };
        Assert.Equal(StageOutcome.NotDeleted,w.Run(StageStep.Discard).Outcome);
        Assert.Equal(0,w.Deletes);
    }

    [Fact]
    public void DiscardRefusesUnknownProtection()
    {
        var w = new FakeWatch { ProtectionUnknown = true };
        w.Put(Waiting,Name,Build);
        Refused(w,StageStep.Discard);
        Assert.Equal(0,w.Deletes);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SaysWhetherAVerifiedCopyCanStillBeDiscarded(bool writable)
    {
        var w = new FakeWatch();
        w.OnCreate = () => w.Hidden.Add(Waiting);
        if (writable) w.Writable.Add(Waiting);
        var result = w.Run();
        Assert.Equal(StageOutcome.StagedVerified,result.Outcome);
        Assert.Equal(!writable,result.Message.Contains("cannot be discarded"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AVerifiedCopyStaysVerifiedWhenItsProtectionIsUnknown(bool fails)
    {
        var w = new FakeWatch();
        w.OnCreate = () =>
        {
            if (fails) w.ProtectionFailure = Fault(true);
            else w.ProtectionUnknown = true;
        };
        var result = w.Run();
        Assert.Equal(StageOutcome.StagedVerified,result.Outcome);
        Assert.Contains("unknown",result.Message);
        Assert.DoesNotContain("protects",result.Message);
    }

    [Theory]
    [InlineData("name")]
    [InlineData("parent")]
    [InlineData("folder")]
    [InlineData("failure")]
    public void DiscardNeedsTheWatchToConfirmTheFileFirst(string fault)
    {
        var w = new FakeWatch();
        w.Put(Waiting,Name,Build);
        var file = w.Objects[Waiting];
        if (fault == "failure") w.AskFailure = Fault(false);
        else w.WatchSays[Waiting] = fault switch
        {
            "name" => file with { Name = "SECRET.fnt" },
            "parent" => file with { Parent = Garmin },
            _ => file with { IsFolder = true }
        };
        Assert.Equal(StageOutcome.NotDeleted,w.Run(StageStep.Discard).Outcome);
        Assert.Equal(0,w.Deletes);
    }

    [Fact]
    public void DeletedMeansTheWatchNoLongerKnowsTheFile()
    {
        var w = new FakeWatch();
        w.Put(Waiting,Name,Build);
        w.WatchSays[Waiting] = w.Objects[Waiting];
        Unverified(w.Run(StageStep.Discard));
        Assert.Equal(1,w.Deletes);
    }

    [Fact]
    public void DiscardOnlyTheVisibleWaitingObject()
    {
        var w = new FakeWatch { Free = null };
        w.Put(Waiting,Name,Original);
        w.OrdinaryOnly.Add(Waiting);
        var expected = w.Objects[Waiting];
        Assert.Equal(StageOutcome.Discarded,w.Run(StageStep.Discard).Outcome);
        Assert.Equal(["read","close read","write","close write"],w.Sessions);
        Assert.Equal(0,w.Creates);
        Assert.Equal(1,w.Deletes);
        Assert.Equal(expected,w.Deleted);
        Assert.False(w.Objects.ContainsKey(Waiting));
        Assert.Equal(Original,w.Data[Imported]);
        Assert.Equal(3,w.Reads.Count(h => h == Imported));
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("hidden")]
    [InlineData("short")]
    [InlineData("case")]
    [InlineData("duplicate")]
    [InlineData("nested")]
    [InlineData("folder")]
    [InlineData("no import")]
    [InlineData("model")]
    public void DiscardRequiresOneExactRemovableName(string fault)
    {
        var w = new FakeWatch();
        w.Put(Waiting,Name,Build);
        var file = w.Objects[Waiting];
        switch (fault)
        {
            case "missing": w.Objects.Remove(Waiting); break;
            case "hidden": w.Hidden.Add(Waiting); break;
            case "short": w.Objects[Waiting] = file with { Name = "D123401.tmp" }; break;
            case "case": w.Objects[Waiting] = file with { Name = Name.ToLowerInvariant() }; break;
            case "duplicate": w.Put(8,"D123401.tmp",Original,true); break;
            case "nested": w.Objects[Waiting] = file with { Parent = 9 }; break;
            case "folder": w.Objects[Waiting] = file with { IsFolder = true }; break;
            case "no import": w.Objects.Remove(Imported); break;
            case "model": w.Manifest(software:"1234"); break;
        }
        Refused(w,StageStep.Discard);
    }

    [Fact]
    public void DiscardRechecksVisibility()
    {
        var w = new FakeWatch();
        w.Put(Waiting,Name,Build);
        w.OpeningWrite = () => w.Hidden.Add(Waiting);
        Assert.Equal(StageOutcome.NotDeleted,w.Run(StageStep.Discard).Outcome);
        Assert.Equal(0,w.Deletes);
    }

    [Theory]
    [InlineData("exception")]
    [InlineData("still visible")]
    [InlineData("hidden alias")]
    [InlineData("renamed instead")]
    [InlineData("changed import")]
    [InlineData("listing failed")]
    public void UncertainDeletionIsNeverRetried(string fault)
    {
        var w = new FakeWatch { KeepDeleted = fault == "still visible" };
        w.Put(Waiting,Name,Build);
        w.OnDelete = () =>
        {
            switch (fault)
            {
                case "exception": throw Fault(true);
                case "hidden alias": w.Put(8,"d123401.TMP",Build,true); break;
                case "renamed instead": w.Put(Waiting,"SECRET.txt",Build,true); break;
                case "changed import": w.Data[Imported][0]++; break;
                case "listing failed": w.VendorFails = true; break;
            }
        };
        Unverified(w.Run(StageStep.Discard));
        Assert.Equal(1,w.Deletes);
        Assert.Equal(0,w.Creates);
    }
}
