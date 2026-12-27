using GarminGeorgian.Core;
using GarminInspect.Core;
using GarminStage.Core;
using GarminStage.Tests;

namespace GarminGeorgian.Tests;

public class WorkflowTests : Workspace, IWatchAccess
{
    private const string Id = @"\\?\usb#vid_091e&pid_4e77#SERIALSECRET";
    private const int Lost = unchecked((int)0x8007048F);
    private static readonly StageTarget[] Targets = [.. SyntheticFonts.Targets];
    private static readonly byte[][] Originals = [.. Targets.Select(t => SyntheticFonts.Original(t.Part))];
    private static readonly byte[][] Georgian = [.. Targets.Select(t => SyntheticFonts.Georgian(t.Part))];

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now = new(2026,12,27,5,0,0,TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private readonly Clock clock = new();
    private FakeWatch fake = Watch(Originals);
    private List<string> ids = [Id];
    private Action? asking;   // Runs whenever the app looks for the watch.
    private readonly List<string> statuses = [];

    private static FakeWatch Watch(byte[][] fonts) => new(Targets.Zip(fonts).ToArray());
    IReadOnlyList<string> IWatchAccess.DeviceIds() { asking?.Invoke(); return [.. ids]; }
    IReadOnlyMtpSource IWatchAccess.OpenRead(string id) { Assert.Contains(id,ids); return fake.OpenRead(); }
    IStagingWatch IWatchAccess.OpenWrite(string id, StageTarget target) { Assert.Contains(id,ids); return fake.OpenWrite(); }

    private Workflow Start(int fontsPerRestart = 3)
    {
        var app = new Workflow(this,Paths,Targets,clock,fontsPerRestart);
        app.Changed += () =>
        {
            foreach (var language in Enum.GetValues<Language>()) statuses.Add(Texts.Get(language,app.Status));
            Assert.DoesNotContain("SECRET",Texts.Get(Language.English,app.Status) + app.Details.Replace("Model SECRET",""));
        };
        return app;
    }

    private Workflow Ready(int fontsPerRestart = 3)
    {
        var app = Start(fontsPerRestart);
        app.Read();
        app.BackUp();
        Assert.Equal(TextId.BackupDone,app.Status.Id);
        return app;
    }

    private static void Says(Workflow app, TextId id, bool stay = false, TextId? first = null)
    {
        Assert.Equal((id,stay,first),(app.Status.Id,app.Status.DoNotUnplug,app.Status.First));
    }

    private string[] Waiting() => fake.Objects.Values.Where(o => o.Name.EndsWith(".tmp")).Select(o => o.Name[..^4]).ToArray();

    [Fact]
    public void ReadBackUpWriteRestartRead()
    {
        var app = Start();
        Says(app,TextId.Welcome);
        app.Read();
        Says(app,TextId.BackUpFirst);
        Assert.Contains("006-D8945-50: Original, waiting: None",app.Details);
        app.BackUp();
        Says(app,TextId.BackupDone);
        app.Read();
        Says(app,TextId.Ready);
        Assert.Equal([3],app.Status.Values);
        statuses.Clear();
        app.Write(false);
        Says(app,TextId.RestartNow);
        Assert.Equal(["Copying: Title line (1 of 3). Do not unplug the watch.","Copying: Message text (2 of 3). Do not unplug the watch.",
            "Copying: Sender's name (3 of 3). Do not unplug the watch."],statuses.Where(s => s.StartsWith("Copying")));
        Assert.All(app.State.Reading!.Fonts,f => Assert.Equal((FontState.Original,WaitingState.Georgian),(f.State,f.Waiting)));
        Assert.Equal(TextId.RestartToLoad,app.For(AppAction.Write).Reason);
        fake.Restart();
        app.Read();
        Says(app,TextId.Finished);
        Assert.Equal(Georgian,fake.ImportedContents());
        Assert.Empty(app.State.Unfinished);
    }

    [Fact]
    public void RestoreAllAndRestart()
    {
        fake = Watch(Georgian);
        var app = Ready();
        app.Restore(false);
        Says(app,TextId.RestartNow);
        fake.Restart();
        Assert.Equal(Originals,fake.ImportedContents());
        app.Read();
        Says(app,TextId.Ready);
        app.Write(false);
        fake.Restart();
        Assert.Equal(Georgian,fake.ImportedContents());
    }

    [Fact]
    public void OneFontPerRestartNeedsThreeRounds()
    {
        var app = Ready(fontsPerRestart: 1);
        foreach (int left in (int[])[2,1,0])
        {
            app.Write(false);
            Says(app,left > 0 ? TextId.RestartThenAgain : TextId.RestartNow);
            if (left > 0) Assert.Equal([left],app.Status.Values);
            Assert.Single(Waiting());
            fake.Restart();
            app.Read();
        }
        Says(app,TextId.Finished);
        Assert.Equal(3,fake.Creates);
    }

    [Theory]
    [InlineData(1,"before")]
    [InlineData(1,"half")]
    [InlineData(1,"after")]
    [InlineData(2,"before")]
    [InlineData(2,"half")]
    [InlineData(2,"after")]
    [InlineData(3,"half")]
    public void AFailedCopyGetsExactlyOneClearAnswer(int copy, string how)
    {
        var app = Ready();
        fake.OnCreate = () =>
        {
            if (fake.Creates != copy) return;
            var file = fake.Objects.Values.Last(o => o.Name.EndsWith(".tmp"));
            if (how == "before") { fake.Objects.Remove(file.Handle); fake.Data.Remove(file.Handle); }
            if (how == "half") fake.Put(file.Handle,file.Name,fake.Data[file.Handle][..2000]);
            throw new IOException("SECRET");
        };
        app.Write(false);
        Assert.Equal(copy,fake.Creates);
        if (how == "half")
        {
            Says(app,TextId.RemoveThenLook,stay: true,first: TextId.NotAllCopied);
            Assert.Equal(TextId.RemoveFirst,app.For(AppAction.Write).Reason);
            var earlier = fake.Objects.Values.Where(o => o.Name.EndsWith(".tmp")).Take(copy - 1).ToArray();
            app.RemoveWaiting();
            // Only the broken copy goes. The earlier ones are whole and stay for the restart.
            Assert.Equal(1,fake.Deletes);
            Assert.Equal(earlier,fake.Objects.Values.Where(o => o.Name.EndsWith(".tmp")));
            if (copy == 1) Says(app,TextId.Removed);
            else Says(app,TextId.RestartToLoad,first: TextId.Removed);
        }
        else Says(app,TextId.SafeToUnplug,first: TextId.NotAllCopied);
        Assert.Empty(app.State.Unfinished);
        // What was copied before stays and loads. The rest can be written afterwards.
        fake.OnCreate = null;
        fake.Restart();
        app.Read();
        app.Write(false);
        fake.Restart();
        app.Read();
        Says(app,TextId.Finished);
    }

    [Fact]
    public void AProtectedHalfCopyNeedsHelp()
    {
        var app = Ready();
        fake.OnCreate = () =>
        {
            fake.Put(FakeWatch.Waiting,Targets[0].Part + ".tmp",Georgian[0][..500],hidden: true);
            throw new IOException("SECRET");
        };
        app.Write(false);
        Says(app,TextId.KeepChargingAndAsk,stay: true,first: TextId.NotAllCopied);
        Assert.Equal(TextId.Protected,app.For(AppAction.RemoveWaiting).Reason);
    }

    [Fact]
    public void ALostConnectionDuringTheCopyWarnsUntilItIsRead()
    {
        var app = Ready();
        fake.OnCreate = () =>
        {
            fake.Put(FakeWatch.Waiting,Targets[0].Part + ".tmp",Georgian[0][..500]);
            ids.Clear();
            throw new IOException("SECRET",Lost);
        };
        app.Write(false);
        Says(app,TextId.ReconnectAndRead,stay: true,first: TextId.NotAllCopied);
        app.Read();   // Still unplugged. The warning must not turn into a plain "no watch".
        Says(app,TextId.ReconnectAndRead,stay: true,first: TextId.NoWatch);
        ids = [Id + "2"];
        app.Read();
        Says(app,TextId.RemoveThenLook,stay: true);
        app.RemoveWaiting();
        Says(app,TextId.Removed);
        Assert.Empty(Waiting());
    }

    [Fact]
    public void KilledMidCopyWarnsAtTheNextStart()
    {
        var app = Ready();
        string saved = Paths.LogFile + ".saved";
        fake.OnCreate = () =>
        {
            // What is on disk while the copy runs is all that a killed app leaves.
            File.Copy(Paths.LogFile,saved);
            fake.Put(FakeWatch.Waiting,Targets[0].Part + ".tmp",[]);
            throw new IOException("SECRET");
        };
        app.Write(false);
        File.Move(saved,Paths.LogFile,true);
        var next = Start();
        Says(next,TextId.ReconnectAndRead,stay: true);
        Assert.Equal([Targets[0].Part],next.State.Unfinished);
        next.Read();
        Says(next,TextId.RemoveThenLook,stay: true);
        next.RemoveWaiting();
        Says(next,TextId.Removed);
        Says(Start(),TextId.Welcome);
    }

    [Theory]
    [InlineData("other content")]
    [InlineData("unreadable")]
    public void AnInterruptionNeverMakesAnotherFileOurs(string kind)
    {
        var app = Ready();
        fake.OnCreate = () =>
        {
            ids.Clear();
            throw new IOException("SECRET",Lost);
        };
        app.Write(false);
        // Another watch of this model, with an update from Garmin waiting under the same name.
        fake = Watch(Originals);
        fake.Put(FakeWatch.Waiting,Targets[0].Part + ".tmp",[1,2,3]);
        if (kind == "unreadable") fake.ReadFailure = h => h == FakeWatch.Waiting ? new UnauthorizedAccessException("SECRET") : null;
        ids = [Id + "2"];
        app.Read();
        Says(app,TextId.KeepChargingAndAsk,stay: true);
        Assert.False(app.For(AppAction.Write).Enabled);
        Assert.Throws<InvalidOperationException>(app.RemoveWaiting);
        Assert.Equal([1,2,3],fake.Data[FakeWatch.Waiting]);
        Assert.Equal([Targets[0].Part],app.State.Unfinished);
    }

    // Without the log, and without anything to compare it with.
    [Theory]
    [InlineData(FakeWatch.Waiting)]
    [InlineData(FakeWatch.Imported)]
    public void WhatCannotBeReadIsNoReasonToRestart(uint refused)
    {
        fake.Put(FakeWatch.Waiting,Targets[0].Part + ".tmp",Georgian[0][..500]);
        fake.ReadFailure = h => h == refused ? new UnauthorizedAccessException("SECRET") : null;
        var app = Start();
        app.Read();
        Says(app,TextId.KeepChargingAndAsk,stay: true);
        Assert.False(app.For(AppAction.RemoveWaiting).Enabled);
    }

    // Garmin's own update over a font that Garmin changed before: that one is loaded by a restart.
    [Fact]
    public void AnUpdateFromGarminStillMeansRestart()
    {
        fake = Watch([[1,2,3],Originals[1],Originals[2]]);
        fake.Put(FakeWatch.Waiting,Targets[0].Part + ".tmp",[1,2,3,4]);
        var app = Start();
        app.Read();
        Says(app,TextId.RestartFirst);
    }

    [Fact]
    public void AnEmptyWaitingFileNeverMeansRestart()
    {
        fake.Put(FakeWatch.Waiting,Targets[0].Part + ".tmp",[]);
        var app = Start();
        app.Read();
        Says(app,TextId.KeepChargingAndAsk,stay: true);
    }

    [Theory]
    [InlineData("damaged")]
    [InlineData("locked")]
    public void ALogThatCannotBeReadCountsAsAnOpenCopy(string how)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Paths.LogFile)!);
        File.WriteAllText(Paths.LogFile,how == "damaged" ? "{\"utc\":\"2026" : "");
        using (how == "locked" ? new FileStream(Paths.LogFile,FileMode.Open,FileAccess.ReadWrite,FileShare.None) : null)
        {
            fake.Put(FakeWatch.Waiting,Targets[0].Part + ".tmp",[]);
            var app = Start();
            Says(app,TextId.ReconnectAndRead,stay: true);
            app.Read();
            Says(app,TextId.KeepChargingAndAsk,stay: true);   // A doubt is no proof that the file is ours.
            Assert.False(app.For(AppAction.RemoveWaiting).Enabled);
        }
        fake = Watch(Originals);
        Start().Read();   // Nothing is waiting, so the doubt is gone.
        Says(Start(),TextId.Welcome);
    }

    [Fact]
    public void ACopyThatChangesAfterItsCheckNeverLeadsToARestart()
    {
        var clean = Ready();
        int calls = 0;
        asking = () => calls++;
        clean.Write(false);
        Says(clean,TextId.RestartNow);
        int all = calls;
        foreach (int call in (int[])[all - 1,all])   // Before the last check of all copies, and before the look after it.
        {
            (asking,calls,fake) = (null,0,Watch(Originals));
            var app = Start();
            app.Read();
            asking = () =>
            {
                if (++calls == call) fake.Data[fake.Objects.Values.First(o => o.Name.EndsWith(".tmp")).Handle][100] ^= 1;
            };
            app.Write(false);
            Assert.Equal(3,fake.Creates);
            Says(app,TextId.KeepChargingAndAsk,stay: true,first: call == all ? null : TextId.NotAllCopied);
            asking = null;
            var next = Start();
            Says(next,TextId.ReconnectAndRead,stay: true);
            next.Read();
            Says(next,TextId.KeepChargingAndAsk,stay: true);
        }
    }

    [Theory]
    [InlineData("no manifest",false)]
    [InlineData("no model",false)]
    [InlineData("other model",false)]
    [InlineData("other model",true)]
    public void AWatchThatStopsNamingItsModelIsNotSafe(string how, bool copied)
    {
        var app = Ready();
        fake.OnCreate = () =>
        {
            if (fake.Creates < 3) return;
            if (!copied) fake.Put(fake.Objects.Values.Last(o => o.Name.EndsWith(".tmp")).Handle,Targets[2].Part + ".tmp",Georgian[2][..500]);
            asking = () =>
            {
                if (copied && fake.Sessions.Count(s => s == "read") < 6) return;
                if (how == "no manifest") fake.Objects.Remove(FakeWatch.Xml);
                else fake.Manifest(how == "no model" ? "" : "006-B4586-00");
            };
            if (!copied) throw new IOException("SECRET");
        };
        app.Write(false);
        Assert.Equal(3,fake.Creates);
        Assert.Equal((TextId.ReconnectAndRead,true),(app.Status.Id,app.Status.DoNotUnplug));
        Assert.NotEmpty(app.State.Unfinished);
    }

    [Fact]
    public void AHalfCopyThatWasSeenIsNotForgotten()
    {
        fake.Put(FakeWatch.Waiting,Targets[0].Part + ".tmp",Georgian[0][..500]);   // Not in this PC's log.
        var app = Start();
        app.Read();
        Says(app,TextId.RemoveThenLook,stay: true);
        fake.ReadFailure = h => h == FakeWatch.Waiting ? new UnauthorizedAccessException("SECRET") : null;
        app.RemoveWaiting();
        Says(app,TextId.KeepChargingAndAsk,stay: true,first: TextId.NotRemoved);
        app.Read();
        Says(app,TextId.KeepChargingAndAsk,stay: true);
        app = Start();   // Also not after the app was closed.
        Says(app,TextId.ReconnectAndRead,stay: true);
        app.Read();
        Says(app,TextId.KeepChargingAndAsk,stay: true);
        fake.ReadFailure = null;
        app.Read();
        Says(app,TextId.RemoveThenLook,stay: true);
        app.RemoveWaiting();
        Says(app,TextId.Removed);
        Says(Start(),TextId.Welcome);
    }

    [Theory]
    [InlineData("backup")]
    [InlineData("log")]
    public void TheSecondRemovalIsCheckedAsWell(string lost)
    {
        fake = Watch(Georgian);
        var app = Ready();
        app.Restore(false);
        fake.OnDelete = () =>
        {
            if (lost == "backup") Directory.Delete(Paths.Backups,true);
            else File.SetAttributes(Paths.LogFile,FileAttributes.ReadOnly);
        };
        app.RemoveWaiting();
        File.SetAttributes(Paths.LogFile,FileAttributes.Normal);
        Assert.Equal(1,fake.Deletes);
        Assert.Equal(TextId.NotRemoved,app.Status.First);
        Assert.Equal([WaitingState.None,WaitingState.Original,WaitingState.Original],app.State.Reading!.Fonts.Select(f => f.Waiting));
    }

    [Fact]
    public void ALostConnectionAfterTheLastCheckAsksForAnotherLook()
    {
        var app = Ready();
        int reads = 0;
        fake.ClosingRead = () => { if (Waiting().Length == 3 && ++reads == 1) ids.Clear(); };
        app.Write(false);
        Says(app,TextId.ReconnectAndRead,stay: true);
        ids = [Id];
        app.Read();
        Says(app,TextId.RestartToLoad);
        Assert.Empty(app.State.Unfinished);
    }

    [Fact]
    public void ABackupDeletedBetweenTwoCopiesStopsTheNextCopy()
    {
        var app = Ready();
        fake.OnCreate = () => { if (Directory.Exists(Paths.Backups)) Directory.Delete(Paths.Backups,true); };
        app.Write(false);
        Assert.Equal(1,fake.Creates);
        Says(app,TextId.SafeToUnplug,first: TextId.NotAllCopied);
        Assert.Empty(app.State.Backups);
        Assert.Empty(app.State.OriginalsOnDisk);
        Assert.Single(Waiting());
    }

    [Fact]
    public void TheOnlyOriginalIsNotRemoved()
    {
        fake = Watch([[1,2,3],Originals[1],Originals[2]]);
        fake.Put(FakeWatch.Waiting,Targets[0].Part + ".tmp",Originals[0]);
        var app = Start();
        app.Read();
        Assert.Equal(TextId.RestartToLoad,app.For(AppAction.RemoveWaiting).Reason);
        Assert.Throws<InvalidOperationException>(app.RemoveWaiting);
        fake = Watch(Originals);
        Ready();   // Now this PC has the original.
        fake = Watch([[1,2,3],Originals[1],Originals[2]]);
        fake.Put(FakeWatch.Waiting,Targets[0].Part + ".tmp",Originals[0]);
        app = Start();
        app.Read();
        Assert.True(app.For(AppAction.RemoveWaiting).Enabled);
        Directory.Delete(Paths.Backups,true);
        app.RemoveWaiting();
        Says(app,TextId.RestartToLoad);
        Assert.Equal(0,fake.Deletes);
    }

    [Fact]
    public void ABackupDoesNotHideABrokenCopy()
    {
        fake.Put(FakeWatch.Waiting,Targets[0].Part + ".tmp",Georgian[0][..500]);
        var app = Start();
        app.Read();
        Says(app,TextId.RemoveThenLook,stay: true);
        app.BackUp();
        Says(app,TextId.RemoveThenLook,stay: true,first: TextId.BackupDone);
        ids = [];
        app.Read();
        Says(app,TextId.ReconnectAndRead,stay: true,first: TextId.NoWatch);
    }

    [Fact]
    public void AWatchThatHidesItsSoftwareVersionIsNotReadCompletely()
    {
        fake.Manifest("006-B4587-00","");
        var app = Start();
        app.Read();
        Says(app,TextId.CannotReadWatch);
        Assert.False(app.For(AppAction.Write).Enabled);
    }

    [Fact]
    public void AFailedRemovalNeedsHelp()
    {
        var app = Ready();
        fake.OnCreate = () =>
        {
            fake.Put(FakeWatch.Waiting,Targets[0].Part + ".tmp",Georgian[0][..500]);
            throw new IOException("SECRET");
        };
        app.Write(false);
        fake.KeepDeleted = true;
        app.RemoveWaiting();
        Says(app,TextId.KeepChargingAndAsk,stay: true,first: TextId.NotRemoved);
        fake.KeepDeleted = false;
        fake.OnDelete = () => { ids.Clear(); throw new IOException("SECRET",Lost); };
        app.RemoveWaiting();
        Says(app,TextId.ReconnectAndRead,stay: true,first: TextId.NotRemoved);
        ids = [Id];
        app.Read();
        Says(app,TextId.Ready);
    }

    [Fact]
    public void ACompleteCopyCanBeTakenBackBeforeTheRestart()
    {
        var app = Ready();
        app.Write(false);
        app.RemoveWaiting();
        Says(app,TextId.Removed);
        Assert.Empty(Waiting());
        Assert.Equal((3,3),(fake.Creates,fake.Deletes));
        Assert.Equal(Originals,fake.ImportedContents());
    }

    [Theory]
    [InlineData("other")]
    [InlineData("none")]
    [InlineData("two")]
    public void SwappedWatchIsNeverWritten(string now)
    {
        var app = Ready();
        ids = now switch { "other" => [Id + "2"], "none" => [], _ => [Id,Id + "2"] };
        app.Write(false);
        Says(app,TextId.ReadAgain);
        Assert.Null(app.State.Reading);
        Assert.Equal(0,fake.Creates);
        Assert.DoesNotContain("write",fake.Sessions);
        Assert.False(File.Exists(Paths.LogFile));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public void SwappedBetweenTheSessionsIsNeverWritten(int call)
    {
        var app = Ready();
        int calls = 0;
        asking = () => { if (++calls == call) ids = [Id + "2"]; };
        app.Write(false);
        Says(app,TextId.ReadAgain);
        Assert.Equal(0,fake.Creates);
        Assert.Empty(app.State.Unfinished);
    }

    [Fact]
    public void UnpluggedBeforeWritingSendsNothing()
    {
        var app = Ready();
        fake.ReadFailure = _ => new IOException("SECRET",Lost);
        app.Write(false);
        Says(app,TextId.ReadAgain);
        Assert.Equal(0,fake.Creates);
    }

    [Fact]
    public void NoLogNoWrite()
    {
        var app = Ready();
        Directory.CreateDirectory(Paths.LogFile);   // A folder in its place.
        app.Write(false);
        Says(app,TextId.CannotLog);
        Assert.Equal(0,fake.Creates);
        Assert.DoesNotContain("write",fake.Sessions);
    }

    [Fact]
    public void OtherSoftwareNeedsConsent()
    {
        fake.Manifest("006-B4587-00","1705");
        var app = Ready();
        Assert.False(app.State.Reading!.KnownSoftware);
        Assert.Throws<InvalidOperationException>(() => app.Write(false));
        Assert.Equal(0,fake.Creates);
        app.Write(true);
        Says(app,TextId.RestartNow);
        fake.Restart();
        Assert.Equal(Georgian,fake.ImportedContents());
        app.Read();
        Assert.Throws<InvalidOperationException>(() => app.Restore(false));
    }

    [Fact]
    public void AnUpdateBetweenReadingAndWritingStopsTheWrite()
    {
        var app = Ready();
        fake.Manifest("006-B4587-00","1705");
        app.Write(true);   // The tick was not asked for, because the reading said 16.12.
        Says(app,TextId.ReadAgain);
        Assert.Equal(0,fake.Creates);
    }

    [Fact]
    public void ChangedFontAfterUpdateAllowsBackupOnly()
    {
        fake = Watch([Originals[0],[1,2,3],Originals[2]]);
        var app = Start();
        app.Read();
        Says(app,TextId.UnknownFont);
        Assert.Contains(SyntheticFonts.Hash([1,2,3]),app.Details);
        app.BackUp();
        Says(app,TextId.BackupDone);
        Assert.Throws<InvalidOperationException>(() => app.Write(true));
        Assert.Throws<InvalidOperationException>(() => app.Restore(true));
    }

    [Fact]
    public void AnotherModelAllowsBackupOnly()
    {
        fake.Manifest("006-B4586-00");
        var app = Start();
        app.Read();
        Says(app,TextId.OtherModel);
        app.BackUp();
        Says(app,TextId.BackupDone);
        Assert.Throws<InvalidOperationException>(() => app.Write(true));
    }

    [Fact]
    public void ABackupDeletedMeanwhileIsNoticed()
    {
        var app = Ready();
        Directory.Delete(Paths.Backups,true);
        app.Write(false);
        Says(app,TextId.BackUpFirst);
        Assert.Equal(0,fake.Creates);
        Assert.Equal(TextId.BackUpFirst,app.For(AppAction.Write).Reason);
        Assert.Empty(app.State.Backups);
    }

    [Theory]
    [InlineData(0x80070005u,TextId.WatchBusy)]
    [InlineData(0x800700AAu,TextId.WatchBusy)]
    [InlineData(0x8007048Fu,TextId.Disconnected)]
    [InlineData(0x80004005u,TextId.CannotReadWatch)]
    public void ErrorsFromTheWatchAreExplained(uint code, TextId expected)
    {
        var app = Start();
        fake.ReadFailure = _ => new IOException("SECRET",unchecked((int)code));
        app.Read();
        Says(app,expected);
        Assert.Contains($"0x{code:X8}",app.Details);
        Assert.Null(app.State.Reading);
    }

    [Fact]
    public void NoWatchAndSeveralWatches()
    {
        var app = Start();
        ids = [];
        app.Read();
        Says(app,TextId.NoWatch);
        ids = [Id,Id + "2"];
        app.Read();
        Says(app,TextId.SeveralWatches);
    }

    [Fact]
    public void ADiskErrorIsNotBlamedOnTheWatch()
    {
        var app = Start();
        app.Read();
        Directory.CreateDirectory(Paths.Root);
        File.WriteAllText(Paths.Backups,"x");   // A file in the place of the folder.
        app.BackUp();
        Says(app,TextId.DiskProblem);
        Assert.NotNull(app.State.Reading);
        File.Delete(Paths.Backups);
        app.BackUp();
        Says(app,TextId.BackupDone);
    }

    [Fact]
    public void AnIncompleteBackupSaysSo()
    {
        var app = Start();
        app.Read();
        fake.ReadFailure = h => h == 7 ? new IOException("SECRET") : null;
        app.BackUp();
        Says(app,TextId.BackupIncomplete);
        Assert.False(app.State.Backups[0].Complete);
        Assert.Null(app.State.Reading);   // What was read before may no longer be true.
    }

    [Fact]
    public void ForeignFilesAreLeftAlone()
    {
        fake.Put(30,"D999999.tmp",[1]);
        var app = Ready();
        app.Read();
        Says(app,TextId.RestartFirst);
        Assert.Equal(TextId.NothingToRemove,app.For(AppAction.RemoveWaiting).Reason);
        Assert.Throws<InvalidOperationException>(app.RemoveWaiting);
    }

    [Fact]
    public void TheLastAnswerMovesDuringALongRead()
    {
        var app = Start();
        List<DateTimeOffset> seen = [];
        fake.Transfer = (_,bytes) => { clock.Now += TimeSpan.FromMinutes(1); seen.Add(app.LastAnswer); return bytes; };
        app.Read();
        Assert.True(seen.Count >= 4);
        Assert.Equal(seen.Distinct(),seen);
        Assert.Equal(clock.Now,app.LastAnswer);
    }

    [Fact]
    public void NothingPrivateAnywhere()
    {
        var app = Ready();
        app.Write(false);
        fake.Restart();
        app.Read();
        app.Restore(false);
        foreach (string file in Directory.GetFiles(Paths.Root,"*",SearchOption.AllDirectories).Where(f => !f.EndsWith(".fnt")))
        {
            string text = File.ReadAllText(file);
            Assert.DoesNotContain("SERIALSECRET",text);
            Assert.DoesNotContain("UNITSECRET",text);
            Assert.DoesNotContain("usb#",text);
        }
        Assert.Equal(18,File.ReadAllLines(Paths.LogFile).Length);   // Start, end and "seen whole" for each of six copies.
    }
}
