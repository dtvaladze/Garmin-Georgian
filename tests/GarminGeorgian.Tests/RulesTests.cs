using GarminGeorgian.Core;
using GarminStage.Core;
using GarminStage.Tests;

namespace GarminGeorgian.Tests;

public class RulesTests
{
    private static readonly StageTarget[] Targets = [.. SyntheticFonts.Targets];
    private static readonly HashSet<string> All = [.. SyntheticFonts.Parts], None = [];
    private const long Reserve = 16 * 1024 * 1024;

    private static FontStatus Font(int i, FontState state = FontState.Original, WaitingState waiting = WaitingState.None, bool removable = true) =>
        new(Targets[i],state,waiting,removable && waiting is not (WaitingState.None or WaitingState.Foreign or WaitingState.Unconfirmed),[]);
    private static WatchReading Reading(params FontStatus[] fonts) => new("Instinct 3","16.12",true,true,64,long.MaxValue,
        fonts.Length > 0 ? fonts : [Font(0),Font(1),Font(2)],fonts.Any(f => f.Waiting == WaitingState.Foreign));
    private static AppState State(WatchReading? reading, IReadOnlySet<string>? originals = null) => new(reading,[],originals ?? All,None);
    private static TextId? Reason(AppAction action, AppState state)
    {
        var result = Rules.For(action,state);
        Assert.Equal(result.Enabled,result.Reason == null);
        return result.Reason;
    }

    [Fact]
    public void WithoutAReadingOnlyReadingWorks()
    {
        Assert.Null(Reason(AppAction.Read,State(null)));
        Assert.All((AppAction[])[AppAction.BackUp,AppAction.Write,AppAction.Restore,AppAction.RemoveWaiting],
            a => Assert.Equal(TextId.ReadFirst,Reason(a,State(null))));
    }

    [Fact]
    public void AnotherModelCanOnlyBeBackedUp()
    {
        var other = Reading() with { RightModel = false, Fonts = [] };
        Assert.Null(Reason(AppAction.BackUp,State(other)));
        Assert.All((AppAction[])[AppAction.Write,AppAction.Restore,AppAction.RemoveWaiting],a => Assert.Equal(TextId.OtherModel,Reason(a,State(other))));
        Assert.Equal(TextId.NoFonts,Reason(AppAction.BackUp,State(other with { FontCount = 0 })));
    }

    [Fact]
    public void WriteAndRestoreOnAKnownWatch()
    {
        Assert.Null(Reason(AppAction.Write,State(Reading())));
        Assert.Equal(TextId.AllOriginal,Reason(AppAction.Restore,State(Reading())));
        var georgian = Reading([Font(0,FontState.Georgian),Font(1,FontState.Georgian),Font(2,FontState.Georgian)]);
        Assert.Equal(TextId.AllGeorgian,Reason(AppAction.Write,State(georgian)));
        Assert.Null(Reason(AppAction.Restore,State(georgian)));
        var mixed = Reading([Font(0,FontState.Georgian),Font(1),Font(2)]);
        Assert.Null(Reason(AppAction.Write,State(mixed)));
        Assert.Null(Reason(AppAction.Restore,State(mixed)));
        // Another software version does not turn the buttons off. The confirmation asks for an extra tick.
        Assert.Null(Reason(AppAction.Write,State(Reading() with { KnownSoftware = false })));
    }

    [Theory]
    [InlineData(WaitingState.Incomplete,TextId.RemoveFirst)]
    [InlineData(WaitingState.Unconfirmed,TextId.KeepChargingAndAsk)]
    [InlineData(WaitingState.Foreign,TextId.RestartFirst)]
    [InlineData(WaitingState.Georgian,TextId.RestartToLoad)]
    [InlineData(WaitingState.Original,TextId.RestartToLoad)]
    public void AnyWaitingFileStopsBothCopies(WaitingState waiting, TextId reason)
    {
        var state = State(Reading([Font(0,FontState.Georgian),Font(1),Font(2,waiting: waiting)]));
        Assert.Equal(reason,Reason(AppAction.Write,state));
        Assert.Equal(reason,Reason(AppAction.Restore,state));
        Assert.Equal(waiting switch
        {
            WaitingState.Foreign => TextId.NothingToRemove, WaitingState.Unconfirmed => TextId.KeepChargingAndAsk, _ => (TextId?)null
        },Reason(AppAction.RemoveWaiting,state));
    }

    [Fact]
    public void AForeignFileOfAnotherFontStopsBothCopies()
    {
        var state = State(Reading([Font(0,FontState.Georgian),Font(1),Font(2)]) with { ForeignWaiting = true });
        Assert.Equal(TextId.RestartFirst,Reason(AppAction.Write,state));
        Assert.Equal(TextId.RestartFirst,Reason(AppAction.Restore,state));
    }

    [Fact]
    public void TheMostUrgentReasonComesFirst()
    {
        var state = State(Reading([Font(0,FontState.Unknown,WaitingState.Incomplete),Font(1,waiting: WaitingState.Foreign),Font(2,waiting: WaitingState.Original)]),None);
        Assert.Equal(TextId.RemoveFirst,Reason(AppAction.Write,state));
    }

    [Fact]
    public void AnUnknownFontAllowsABackupOnly()
    {
        var state = State(Reading([Font(0,FontState.Georgian),Font(1,FontState.Unknown),Font(2)]));
        Assert.Equal(TextId.UnknownFont,Reason(AppAction.Write,state));
        Assert.Equal(TextId.UnknownFont,Reason(AppAction.Restore,state));
        Assert.Null(Reason(AppAction.BackUp,state));
    }

    [Fact]
    public void WritingNeedsAllOriginalsAndRestoringOnlyItsOwn()
    {
        var mixed = Reading([Font(0,FontState.Georgian),Font(1),Font(2)]);
        var first = new HashSet<string> { Targets[0].Part };
        Assert.Equal(TextId.BackUpFirst,Reason(AppAction.Write,State(mixed,first)));
        Assert.Null(Reason(AppAction.Restore,State(mixed,first)));
        Assert.Equal(TextId.BackUpFirst,Reason(AppAction.Restore,State(mixed,new HashSet<string> { Targets[1].Part })));
    }

    [Theory]
    [InlineData(AppAction.Write)]
    [InlineData(AppAction.Restore)]
    public void SpaceMustCoverEverythingThatWillBeCopied(AppAction action)
    {
        var state = action == AppAction.Write ? FontState.Original : FontState.Georgian;
        var reading = Reading([Font(0,state),Font(1,state),Font(2,state)]);
        long needed = Targets.Sum(t => action == AppAction.Write ? t.BuildBytes : t.OriginalBytes) + Reserve;
        Assert.Null(Reason(action,State(reading with { FreeBytes = needed })));
        Assert.Equal(TextId.NoSpace,Reason(action,State(reading with { FreeBytes = needed - 1 })));
        Assert.Equal(TextId.NoSpace,Reason(action,State(reading with { FreeBytes = null })));
        Assert.True(Rules.For(action,State(reading with { FreeBytes = needed - 1 }),1).Enabled);
    }

    [Fact]
    public void ACopyTheWatchProtectsCannotBeRemoved()
    {
        Assert.Equal(TextId.NothingToRemove,Reason(AppAction.RemoveWaiting,State(Reading())));
        Assert.Equal(TextId.Protected,Reason(AppAction.RemoveWaiting,State(Reading([Font(0,waiting: WaitingState.Incomplete,removable: false),Font(1),Font(2)]))));
    }

    [Fact]
    public void NextKeepsTheOrderAndTheLimit()
    {
        var reading = Reading([Font(0),Font(1,FontState.Georgian),Font(2)]);
        Assert.Equal([Targets[0],Targets[2]],Rules.Next(AppAction.Write,reading));
        Assert.Equal([Targets[0]],Rules.Next(AppAction.Write,reading,1));
        Assert.Equal([Targets[1]],Rules.Next(AppAction.Restore,reading));
        reading = Reading([Font(0,waiting: WaitingState.Georgian),Font(1,waiting: WaitingState.Incomplete),Font(2,waiting: WaitingState.Foreign)]);
        Assert.Equal([Targets[1]],Rules.Next(AppAction.RemoveWaiting,reading));
        reading = Reading([Font(0,waiting: WaitingState.Georgian),Font(1,waiting: WaitingState.Original),Font(2)]);
        Assert.Equal([Targets[0],Targets[1]],Rules.Next(AppAction.RemoveWaiting,reading));
    }

    // Whole copies must not go while the broken one has to stay.
    [Theory]
    [InlineData(WaitingState.Incomplete,TextId.Protected)]
    [InlineData(WaitingState.Unconfirmed,TextId.KeepChargingAndAsk)]
    public void ABrokenCopyThatCannotBeRemovedKeepsTheOthers(WaitingState waiting, TextId reason)
    {
        var reading = Reading([Font(0,waiting: WaitingState.Georgian),Font(1,waiting: waiting,removable: false),Font(2)]);
        Assert.Empty(Rules.Next(AppAction.RemoveWaiting,reading));
        Assert.Equal(reason,Reason(AppAction.RemoveWaiting,State(reading)));
    }

    [Theory]
    [InlineData(FontState.Original,TextId.BackUpFirst)]
    [InlineData(FontState.Georgian,TextId.BackUpFirst)]
    [InlineData(FontState.Unknown,TextId.RestartToLoad)]   // Only loading it brings the original back.
    public void AWaitingOriginalNeedsOneOnThisPcBeforeItGoes(FontState state, TextId reason)
    {
        var reading = Reading([Font(0,state,WaitingState.Original),Font(1),Font(2)]);
        Assert.Equal(reason,Reason(AppAction.RemoveWaiting,State(reading,None)));
        Assert.Null(Reason(AppAction.RemoveWaiting,State(reading)));
        Assert.Empty(Rules.Next(AppAction.Read,reading));
    }

    private static WatchReading Look(FakeWatch watch, params string[] unfinished) =>
        WatchReading.From(StageSurvey.Read(watch.OpenRead(),SyntheticFonts.Targets),unfinished.ToHashSet(),None);
    private static FakeWatch Watch() => new([(Targets[0],SyntheticFonts.Original(Targets[0].Part)),(Targets[1],SyntheticFonts.Georgian(Targets[1].Part)),(Targets[2],[1,2,3])]);

    [Fact]
    public void RecognisesTheThreeStatesOnAWatch()
    {
        var reading = Look(Watch());
        Assert.True(reading is { RightModel: true, KnownSoftware: true, Software: "16.12", ForeignWaiting: false });
        Assert.Equal([FontState.Original,FontState.Georgian,FontState.Unknown],reading.Fonts.Select(f => f.State));
        Assert.All(reading.Fonts,f => Assert.Equal(WaitingState.None,f.Waiting));
        Assert.Equal([2,2,0],reading.Fonts.Select(f => f.KnownFiles.Count));
        var watch = Watch();
        watch.Manifest("006-B4587-00","1705");
        Assert.True(Look(watch) is { RightModel: true, KnownSoftware: false, Software: "17.05" });
        watch.Manifest("006-B4586-00");
        Assert.True(Look(watch) is { RightModel: false, Fonts.Count: 0, FontCount: > 0 });
    }

    [Theory]
    [InlineData("complete",WaitingState.Georgian)]
    [InlineData("original",WaitingState.Original)]
    [InlineData("half",WaitingState.Incomplete)]
    [InlineData("other",WaitingState.Foreign)]
    [InlineData("empty",WaitingState.Unconfirmed)]
    [InlineData("two",WaitingState.Foreign)]
    public void RecognisesWaitingFiles(string kind, WaitingState expected)
    {
        var watch = Watch();
        string part = Targets[1].Part;   // Georgian is loaded. The original's beginning must be known without a backup.
        byte[] bytes = kind switch
        {
            "complete" => SyntheticFonts.Georgian(part), "original" or "two" => SyntheticFonts.Original(part),
            "half" => SyntheticFonts.Original(part)[..3000], "empty" => [], _ => [9,9,9]
        };
        watch.Put(20,part + ".tmp",bytes);
        if (kind == "two") watch.Put(21,"D" + part[5..9] + part[10..] + ".tmp",bytes);
        var font = Look(watch).Fonts[1];
        Assert.Equal(expected,font.Waiting);
        Assert.Equal(expected is not (WaitingState.Foreign or WaitingState.Unconfirmed),font.WaitingRemovable);
        Assert.Equal(expected == WaitingState.Foreign,Look(watch).ForeignWaiting);
        // The log says a copy never ended. That makes a doubtful file no reason to restart, but only an empty one removable.
        font = Look(watch,part).Fonts[1];
        if (expected is WaitingState.Foreign) Assert.Equal((WaitingState.Unconfirmed,false),(font.Waiting,font.WaitingRemovable));
        if (kind == "empty") Assert.Equal((WaitingState.Incomplete,true),(font.Waiting,font.WaitingRemovable));
        // Doubt alone warns and proves nothing.
        font = WatchReading.From(StageSurvey.Read(watch.OpenRead(),SyntheticFonts.Targets),None,new HashSet<string> { part }).Fonts[1];
        Assert.Equal(expected == WaitingState.Foreign ? WaitingState.Unconfirmed : expected,font.Waiting);
        Assert.Equal(expected is not (WaitingState.Foreign or WaitingState.Unconfirmed),font.WaitingRemovable);
    }
}
