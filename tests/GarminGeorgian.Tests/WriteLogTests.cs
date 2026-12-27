using GarminGeorgian.Core;
using GarminStage.Core;

namespace GarminGeorgian.Tests;

public class WriteLogTests : Workspace
{
    private static readonly DateTimeOffset Now = new(2026,12,27,5,0,0,TimeSpan.Zero);
    private const string Part = SyntheticFonts.Title, Other = SyntheticFonts.Text;
    private WriteLog Log => new(Paths.LogFile,SyntheticFonts.Parts);   // A new one each time, as after a restart of the app.

    [Fact]
    public void AStartWithoutAnEndIsUnfinished()
    {
        Assert.Empty(Log.Unfinished());
        Log.Starting(Now,StageStep.Install,Part,"abc");
        Assert.Equal([Part],Log.Unfinished());
        Log.Starting(Now,StageStep.Install,Other,"abc");
        Log.Finished(Now,StageStep.Install,Other,StageOutcome.NotWritten,StageReach.NothingSent);
        Assert.Equal([Part],Log.Unfinished());
        Log.Cleared(Now,Part);
        Assert.Empty(Log.Unfinished());
    }

    [Theory]
    [InlineData(StageOutcome.StagedVerified,true)]   // Until all copies were seen whole after the last one.
    [InlineData(StageOutcome.NotWritten,false)]
    [InlineData(StageOutcome.NotDeleted,false)]
    [InlineData(StageOutcome.Discarded,false)]
    [InlineData(StageOutcome.Unverified,true)]
    public void ACopyStaysOpenUntilItIsSeenWholeOrGone(StageOutcome outcome, bool open)
    {
        Log.Starting(Now,StageStep.Restore,Part,"abc");
        Log.Finished(Now,StageStep.Restore,Part,outcome,StageReach.Started);
        Assert.Equal(open,Log.Unfinished().Contains(Part));
    }

    [Fact]
    public void AFailedRemovalDoesNotForgetTheInterruptedCopy()
    {
        Log.Starting(Now,StageStep.Install,Part,"abc");
        Log.Starting(Now,StageStep.Discard,Part,null);
        Log.Finished(Now,StageStep.Discard,Part,StageOutcome.NotDeleted,StageReach.NothingSent);
        Assert.Equal([Part],Log.Unfinished());
        Log.Finished(Now,StageStep.Discard,Part,StageOutcome.Discarded,StageReach.Committed);
        Assert.Empty(Log.Unfinished());
    }

    [Fact]
    public void ADamagedLineOpensEveryFontAndDoesNotSwallowTheNext()
    {
        Log.Cleared(Now,Part);
        foreach (string damage in (string[])["{\"utc\":\"2026-12","null","[]","{\"part\":7}","{}",
            """{"utc":"2026-12-27T05:00:00+00:00","event":"end","step":"Install","part":"006-D8945-50"}""",
            """{"utc":"2026-12-27T05:00:00+00:00","event":"start","step":"Install","part":"006-D8945-5"}""",
            """{"utc":"2026-12-27T05:00:00+00:00","event":"strat","step":"Install","part":"006-D8945-50"}"""])
        {
            File.AppendAllText(Paths.LogFile,damage);
            Assert.Equal(SyntheticFonts.Parts.Order(),Log.Unfinished().Order());
            foreach (string part in SyntheticFonts.Parts) Log.Cleared(Now,part);
            Assert.Empty(Log.Unfinished());
        }
        Log.Starting(Now,StageStep.Install,Other,"abc");
        Assert.Equal([Other],Log.Unfinished());
    }

    [Fact]
    public void EntriesAreReadableAndTheSameInEveryRegion()
    {
        Log.Starting(Now,StageStep.Install,Part,"abc");
        Log.Finished(Now,StageStep.Install,Part,StageOutcome.StagedVerified,StageReach.Committed);
        Assert.Equal(["""{"utc":"2026-12-27T05:00:00+00:00","event":"start","step":"Install","part":"006-D8945-50","sha256":"abc"}""",
            """{"utc":"2026-12-27T05:00:00+00:00","event":"end","step":"Install","part":"006-D8945-50","outcome":"StagedVerified","reach":"Committed"}"""],
            File.ReadAllLines(Paths.LogFile));
    }

    [Fact]
    public void AStartThatCannotBeWrittenThrows()
    {
        Log.Starting(Now,StageStep.Install,Part,"abc");
        File.SetAttributes(Paths.LogFile,FileAttributes.ReadOnly);
        try
        {
            Assert.ThrowsAny<Exception>(() => Log.Starting(Now,StageStep.Install,Other,"abc"));
            // An end that cannot be written leaves the part open, which is the careful side.
            Log.Finished(Now,StageStep.Install,Part,StageOutcome.StagedVerified,StageReach.Committed);
            Log.Cleared(Now,Part);
            Assert.Equal([Part],Log.Unfinished());
        }
        finally { File.SetAttributes(Paths.LogFile,FileAttributes.Normal); }
    }
}
