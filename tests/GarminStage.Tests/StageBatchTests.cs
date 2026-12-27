using GarminStage.Core;
using static GarminStage.Tests.FakeWatch;

namespace GarminStage.Tests;

public class StageBatchTests
{
    private readonly StageBatch Batch = new(Targets);
    private readonly StageItem[] Both = [new(Target,Build),new(SecondTarget,SecondBuild)];
    private readonly FakeWatch watch = new();
    private static readonly StagedFile First = new(Part,Waiting,Name,Build.Length,Hash(Build));

    [Fact]
    public void TwoFontsThenOneRestart()
    {
        List<StageTarget> starting = [], writing = [];
        List<StageResult> finished = [];
        int reads = 0;
        var result = Batch.Run(StageStep.Install,Both,watch.OpenRead,t =>
        {
            writing.Add(t);
            return watch.OpenWrite();
        },starting.Add,(t,r) =>
        {
            Assert.Equal(starting[^1],t);
            finished.Add(r);
            reads = watch.Reads.Count;
        });

        Assert.Equal((StageOutcome.StagedVerified,StageReach.Committed),(result.Outcome,result.Reach));
        Assert.Null(result.At);
        Assert.Equal(Targets,starting);
        Assert.Equal(Targets,writing);
        Assert.Equal(["read","close read","write","close write","read","close read","write","close write",
            "read","close read"],watch.Sessions);
        Assert.Equal(2,watch.Creates);
        Assert.Equal(0,watch.Deletes);
        Assert.Equal(2,result.Staged.Count);
        Assert.Equal(First,result.Staged[0]);
        var second = result.Staged[1];
        Assert.NotEqual(Waiting,second.Handle);
        Assert.Equal(new StagedFile(SecondPart,second.Handle,SecondPart + ".tmp",SecondBuild.Length,Hash(SecondBuild)),second);
        Assert.Equal(result.Staged,finished.Select(r => r.Staged));
        Assert.All(finished,r => Assert.Equal((StageOutcome.StagedVerified,StageReach.Committed),(r.Outcome,r.Reach)));
        foreach (uint handle in new uint[] { Waiting,second.Handle,Imported,8 })
            Assert.Contains(handle,watch.Reads.Skip(reads));
        Assert.Equal(Build,watch.Data[Waiting]);
        Assert.Equal(SecondBuild,watch.Data[second.Handle]);
        Assert.Equal([Original,SecondOriginal],watch.ImportedContents());
        watch.Restart();
        Assert.Equal([Build,SecondBuild],watch.ImportedContents());
        Assert.DoesNotContain(watch.Objects.Values,o => o.Name.EndsWith(".tmp"));
    }

    [Fact]
    public void RestoreThreeInOneRun()
    {
        var third = Target with { Part = "006-D1234-03" };
        var w = new FakeWatch([(Target,Build),(SecondTarget,SecondBuild),(third,Build)]);
        var batch = new StageBatch([.. Targets,third]);
        StageItem[] items = [new(third,Original),new(SecondTarget,SecondOriginal),new(Target,Original)];
        var result = batch.Run(StageStep.Restore,items,w.OpenRead,_ => w.OpenWrite());
        Assert.Equal(StageOutcome.StagedVerified,result.Outcome);
        Assert.Equal([third.Part,SecondPart,Part],result.Staged.Select(f => f.Part));
        Assert.Equal(3,w.Creates);
        Assert.Equal(0,w.Deletes);
        w.Restart();
        Assert.Equal([Original,SecondOriginal,Original],w.ImportedContents());
    }

    [Theory]
    [InlineData("handle")]
    [InlineData("name")]
    [InlineData("size")]
    [InlineData("content")]
    [InlineData("gone")]
    [InlineData("extra")]
    [InlineData("writing session")]
    [InlineData("watch disagrees")]
    public void EarlierCopyMustBeUntouched(string change)
    {
        watch.ClosingWrite = () =>
        {
            if (watch.Creates != 1) return;
            var file = watch.Objects[Waiting];
            switch (change)
            {
                case "handle": watch.Objects.Remove(Waiting); watch.Put(10,Name,Build); break;
                case "name": watch.Objects[Waiting] = file with { Name = Name.ToUpperInvariant() }; break;
                case "size": watch.Objects[Waiting] = file with { Size = Build.Length + 1 }; break;
                case "content": watch.Data[Waiting][0]++; break;
                case "gone": watch.Objects.Remove(Waiting); break;
                case "extra": watch.Put(10,"SECRET.tmp",[1],hidden:true); break;
                case "writing session": watch.OpeningWrite = () => watch.Data[Waiting][0]++; break;
                case "watch disagrees": watch.OpeningWrite = () => watch.WatchSays[Waiting] = file with { Size = 0 }; break;
            }
        };
        var result = Batch.Run(StageStep.Install,Both,watch.OpenRead,_ => watch.OpenWrite());
        Assert.Equal((StageOutcome.NotWritten,StageReach.NothingSent),(result.Outcome,result.Reach));
        Assert.Equal(SecondTarget,result.At);
        Assert.Equal([First],result.Staged);
        Assert.DoesNotContain("SECRET",result.Message);
        Assert.Equal(1,watch.Creates);
        Assert.Equal(0,watch.Deletes);
    }

    // Reading sessions cannot ask the watch itself. The hash of the whole file says more than its size.
    [Fact]
    public void ASizeUnknownToWindowsDoesNotStopTheSecondCopy()
    {
        watch.OnCreate = () =>
        {
            foreach (var file in watch.Objects.Values.Where(o => o.Name.EndsWith(".tmp")).ToArray())
            {
                watch.WatchSays[file.Handle] = file with { Size = watch.Data[file.Handle].Length };
                watch.Objects[file.Handle] = file with { Size = null };
            }
        };
        var result = Batch.Run(StageStep.Install,Both,watch.OpenRead,_ => watch.OpenWrite());
        Assert.Equal((StageOutcome.StagedVerified,2),(result.Outcome,result.Staged.Count));
    }

    [Fact]
    public void FailureAtTheSecondKeepsTheFirst()
    {
        watch.OnCreate = () => { if (watch.Creates == 2) throw new IOException("SECRET"); };
        List<StageResult> finished = [];
        var result = Batch.Run(StageStep.Install,Both,watch.OpenRead,_ => watch.OpenWrite(),
            after:(_,r) => finished.Add(r));
        Assert.Equal((StageOutcome.Unverified,StageReach.Started),(result.Outcome,result.Reach));
        Assert.Equal(SecondTarget,result.At);
        Assert.Equal([First],result.Staged);
        Assert.Equal(2,finished.Count);
        Assert.Equal(StageReach.Started,finished[1].Reach);
        Assert.Null(finished[1].Staged);
        Assert.DoesNotContain("SECRET",result.Message);
        Assert.Equal(Build,watch.Data[Waiting]);
        Assert.Equal(2,watch.Creates);
        Assert.Equal(0,watch.Deletes);
    }

    [Fact]
    public void CommittedButDifferentIsUnverified()
    {
        watch.OnCreate = () => watch.Data[Waiting][0]++;
        var result = Batch.Run(StageStep.Install,Both,watch.OpenRead,_ => watch.OpenWrite());
        Assert.Equal((StageOutcome.Unverified,StageReach.Committed),(result.Outcome,result.Reach));
        Assert.Equal(Target,result.At);
        Assert.Empty(result.Staged);
        Assert.Equal(1,watch.Creates);
        Assert.Equal(0,watch.Deletes);
    }

    [Theory]
    [InlineData("waiting")]
    [InlineData("extra")]
    [InlineData("import")]
    [InlineData("model")]
    [InlineData("read")]
    [InlineData("close")]
    public void FinalLookCatchesALateChange(string change)
    {
        var result = Batch.Run(StageStep.Install,Both,watch.OpenRead,_ => watch.OpenWrite(),after:(t,_) =>
        {
            if (t != SecondTarget) return;
            switch (change)
            {
                case "waiting": watch.Data[Waiting][0]++; break;
                case "extra": watch.Put(10,"D999999.tmp",[1]); break;
                case "import": watch.Put(Imported,Part + ".fnt",Build,true); break;
                case "model": watch.Manifest("006-B9999-00"); break;
                case "read": watch.ReadFailure = _ => new IOException("SECRET"); break;
                case "close": watch.ClosingRead = () => throw new IOException("SECRET"); break;
            }
        });
        Assert.Equal((StageOutcome.Unverified,StageReach.Committed),(result.Outcome,result.Reach));
        Assert.Null(result.At);
        Assert.Equal(2,result.Staged.Count);
        Assert.DoesNotContain("SECRET",result.Message);
        Assert.Equal(2,watch.Creates);
        Assert.Equal(0,watch.Deletes);
    }

    [Fact]
    public void FinalLookIncludesAnImportOutsideTheBatchEvenIfBothHashesAreKnown()
    {
        var result = Batch.Run(StageStep.Install,[Both[0]],watch.OpenRead,_ => watch.OpenWrite(),
            after:(_,_) => watch.Put(8,SecondPart + ".fnt",SecondBuild,true));
        Assert.Equal((StageOutcome.Unverified,StageReach.Committed),(result.Outcome,result.Reach));
        Assert.Null(result.At);
        Assert.Equal([First],result.Staged);
    }

    [Theory]
    [InlineData(0,2)]
    [InlineData(-1,0)]
    public void SpaceForAllIsCheckedBeforeTheFirst(int extra, int creates)
    {
        watch.Free = 16 * 1024 * 1024 + Build.Length + SecondBuild.Length + extra;
        var result = Batch.Run(StageStep.Install,Both,watch.OpenRead,_ => watch.OpenWrite());
        Assert.Equal(creates,watch.Creates);
        Assert.Equal(creates == 0 ? StageOutcome.NotWritten : StageOutcome.StagedVerified,result.Outcome);
        if (creates == 0) Assert.DoesNotContain("write",watch.Sessions);
    }

    [Theory]
    [InlineData(0,2)]
    [InlineData(-1,1)]
    public void EachCopyNeedsSpaceForOnlyTheRemainingFiles(int extra, int creates)
    {
        watch.ClosingWrite = () => watch.Free = 16 * 1024 * 1024 + SecondBuild.Length + extra;
        var result = Batch.Run(StageStep.Install,Both,watch.OpenRead,_ => watch.OpenWrite());
        Assert.Equal(creates,watch.Creates);
        Assert.Equal(creates == 1 ? StageOutcome.NotWritten : StageOutcome.StagedVerified,result.Outcome);
        Assert.Equal(creates == 1 ? SecondTarget : null,result.At);
    }

    [Fact]
    public void AnotherKnownImportCannotChangeBetweenSessions()
    {
        watch.OpeningWrite = () => watch.Put(8,SecondPart + ".fnt",SecondBuild,true);
        var result = Batch.Run(StageStep.Install,[Both[0]],watch.OpenRead,_ => watch.OpenWrite());
        Assert.Equal((StageOutcome.NotWritten,StageReach.NothingSent),(result.Outcome,result.Reach));
        Assert.Equal(Target,result.At);
        Assert.Equal(0,watch.Creates);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void UnknownOtherFontStopsEverything(bool inWriter)
    {
        if (inWriter) watch.OpeningWrite = () => watch.Data[8][0]++;
        else watch.Data[8][0]++;
        var result = Batch.Run(StageStep.Install,Both,watch.OpenRead,_ => watch.OpenWrite());
        Assert.Equal((StageOutcome.NotWritten,StageReach.NothingSent),(result.Outcome,result.Reach));
        Assert.Equal(Target,result.At);
        Assert.Equal(0,watch.Creates);
    }

    [Fact]
    public void LogFailureMeansNothingIsSent()
    {
        var result = Batch.Run(StageStep.Install,Both,watch.OpenRead,_ => watch.OpenWrite(),
            before:_ => throw new IOException("SECRET"));
        Assert.Equal((StageOutcome.NotWritten,StageReach.NothingSent),(result.Outcome,result.Reach));
        Assert.Equal(Target,result.At);
        Assert.Empty(result.Staged);
        Assert.DoesNotContain("SECRET",result.Message);
        Assert.Equal(0,watch.Creates);
    }

    [Fact]
    public void FailedLogAfterACopyStopsTheBatch()
    {
        var result = Batch.Run(StageStep.Install,Both,watch.OpenRead,_ => watch.OpenWrite(),
            after:(_,_) => throw new IOException("SECRET"));
        Assert.Equal((StageOutcome.Unverified,StageReach.Committed),(result.Outcome,result.Reach));
        Assert.Equal(Target,result.At);
        Assert.Equal([First],result.Staged);
        Assert.DoesNotContain("SECRET",result.Message);
        Assert.Equal(1,watch.Creates);
    }

    [Fact]
    public void AnAmbiguousTargetIsRejectedBeforeTheFirstCopy()
    {
        var batch = new StageBatch([.. Targets,SecondTarget with { Software = "17.05" }]);
        var result = batch.Run(StageStep.Install,Both,watch.OpenRead,_ => watch.OpenWrite());
        Assert.Equal((StageOutcome.NotWritten,StageReach.NothingSent),(result.Outcome,result.Reach));
        Assert.Equal(SecondTarget,result.At);
        Assert.Empty(result.Staged);
        Assert.Empty(watch.Sessions);
        Assert.Equal(0,watch.Creates);
    }

    [Theory]
    [InlineData(false,false,"1705",false)]
    [InlineData(true,false,"1705",true)]
    [InlineData(false,true,"1705",false)]
    [InlineData(true,true,"1705",false)]
    [InlineData(true,false,"SECRET",false)]
    public void OtherSoftwareOnlyWhenAllowed(bool allow, bool wrongModel, string software, bool expected)
    {
        watch.Manifest(wrongModel ? "006-B9999-00" : Target.ModelPart,software);
        var batch = new StageBatch(Targets,allowOtherSoftware:allow);
        var result = batch.Run(StageStep.Install,Both,watch.OpenRead,_ => watch.OpenWrite());
        Assert.Equal(expected ? StageOutcome.StagedVerified : StageOutcome.NotWritten,result.Outcome);
        Assert.DoesNotContain("SECRET",result.Message);
        Assert.Equal(expected ? 2 : 0,watch.Creates);
    }

    [Theory]
    [InlineData("discard")]
    [InlineData("unknown step")]
    [InlineData("empty")]
    [InlineData("duplicate")]
    [InlineData("unlisted")]
    [InlineData("same part")]
    [InlineData("bad bytes")]
    public void RejectInvalidBatchesBeforeSendingAnything(string fault)
    {
        var step = StageStep.Install;
        StageItem[] items = [.. Both];
        switch (fault)
        {
            case "discard": step = StageStep.Discard; break;
            case "unknown step": step = (StageStep)99; break;
            case "empty": items = []; break;
            case "duplicate": items[1] = items[0]; break;
            case "unlisted": items[1] = new(SecondTarget with { Part = "006-D1234-03" },SecondBuild); break;
            case "same part": items[1] = new(SecondTarget with { Software = "17.05" },SecondBuild); break;
            case "bad bytes": items[1] = new(SecondTarget,new byte[SecondBuild.Length]); break;
        }
        var result = Batch.Run(step,items,watch.OpenRead,_ => watch.OpenWrite());
        Assert.Equal((StageOutcome.NotWritten,StageReach.NothingSent),(result.Outcome,result.Reach));
        Assert.Empty(result.Staged);
        Assert.Empty(watch.Sessions);
        Assert.Equal(0,watch.Creates);
        Assert.Equal(0,watch.Deletes);
    }
}
