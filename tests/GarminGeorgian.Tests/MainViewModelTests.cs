using GarminGeorgian.Core;
using GarminInspect.Core;
using GarminStage.Core;
using GarminStage.Tests;

namespace GarminGeorgian.Tests;

public class MainViewModelTests : Workspace, IWatchAccess, IDialogs
{
    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now = new(2026,12,27,5,0,0,TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private readonly Clock clock = new();
    private readonly FakeWatch fake = new(SyntheticFonts.Targets.Select(t => (t,SyntheticFonts.Original(t.Part))).ToArray());
    private readonly List<string> ids = ["watch"];
    private readonly List<(AppAction Action,string Fonts,bool OtherSoftware)> asked = [];
    private readonly List<string> copied = [], opened = [];
    private Consent? answer = new(false);
    private Action<MainViewModel>? working;
    private Action? before, after;
    private MainViewModel? model;

    // The app explains any error in here as one of the watch, also a failed check. So it is kept and shown at the end.
    private Exception? failedCheck;
    IReadOnlyList<string> IWatchAccess.DeviceIds()
    {
        try { working?.Invoke(model!); }
        catch (Exception e) { failedCheck ??= e; }
        return ids;
    }
    IReadOnlyMtpSource IWatchAccess.OpenRead(string id) => fake.OpenRead();
    IStagingWatch IWatchAccess.OpenWrite(string id, StageTarget target) => fake.OpenWrite();
    Consent? IDialogs.Confirm(AppAction action, IReadOnlyList<string> fonts, bool otherSoftware)
    {
        asked.Add((action,string.Join("|",fonts),otherSoftware));
        return answer;
    }
    void IDialogs.OpenFolder(string path) => opened.Add(path);
    void IDialogs.Copy(string text) => copied.Add(text);
    void IDialogs.ShowAbout() { }

    // Work runs at once, on this thread, so a test sees each step in order.
    private MainViewModel Create(Language language = Language.English)
    {
        var settings = new Settings(Paths.SettingsFile) { Language = language };
        model = new(new Workflow(this,Paths,SyntheticFonts.Targets,clock),settings,clock,this,Paths,work => { before?.Invoke(); work(); after?.Invoke(); return Task.CompletedTask; },post => post());
        return model;
    }

    private static ActionViewModel Action(MainViewModel model, AppAction action) => model.Actions.Single(a => a.Action == action);
    private static void Press(MainViewModel model, AppAction action)
    {
        Assert.True(Action(model,action).Command.CanExecute(null));
        Action(model,action).Command.Execute(null);
    }
    private void NoFailedCheck() { if (failedCheck is { } e) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(e); }

    [Fact]
    public void ButtonsFollowTheRulesAndSayWhy()
    {
        var app = Create();
        Assert.Equal([AppAction.Read],app.Actions.Where(a => a.Enabled).Select(a => a.Action));
        Assert.Equal("Read the watch first.",Action(app,AppAction.Write).Explanation);
        Assert.True(Action(app,AppAction.Read).IsNext);
        Press(app,AppAction.Read);
        Assert.Equal("Make a backup first.",Action(app,AppAction.Write).Explanation);
        Assert.Equal("Saves all fonts of the watch on this PC. Changes nothing on the watch.",Action(app,AppAction.BackUp).Explanation);
        Assert.Equal([AppAction.BackUp],app.Actions.Where(a => a.IsNext).Select(a => a.Action));
        Press(app,AppAction.BackUp);
        Assert.True(Action(app,AppAction.Write).IsNext);
        Assert.False(Action(app,AppAction.Restore).Enabled);
        Assert.False(Action(app,AppAction.RemoveWaiting).Visible);
        Press(app,AppAction.Write);
        Assert.True(Action(app,AppAction.RemoveWaiting).Visible);
        Assert.Equal((AppAction.Write,"Title line|Message text|Sender's name",false),Assert.Single(asked));
        Assert.Equal(StatusKind.Good,app.StatusKind);
        Assert.Equal(["Garmin original","Copied, waiting for the restart"],app.Fonts[0].Lines);
        fake.Restart();
        Press(app,AppAction.Read);
        Assert.Equal("Finished. All three fonts are Georgian.",app.Status);
        Assert.All(app.Fonts,f => Assert.Equal(["Georgian"],f.Lines));
    }

    [Fact]
    public void WithoutConsentNothingHappens()
    {
        var app = Create();
        Press(app,AppAction.Read);
        Press(app,AppAction.BackUp);
        answer = null;
        string before = app.Status;
        Press(app,AppAction.Write);
        Assert.Single(asked);
        Assert.Equal(0,fake.Creates);
        Assert.Equal(before,app.Status);
    }

    [Fact]
    public void OtherSoftwareIsAskedAndPassedOn()
    {
        fake.Manifest("006-B4587-00","1705");
        var app = Create();
        Press(app,AppAction.Read);
        Press(app,AppAction.BackUp);
        answer = new(false);   // A dialog that did not get the extra tick.
        Press(app,AppAction.Write);
        Assert.Equal(0,fake.Creates);
        answer = new(true);
        Press(app,AppAction.Write);
        Assert.All(asked,a => Assert.True(a.OtherSoftware));
        Assert.Equal(3,fake.Creates);
    }

    [Fact]
    public void WhileBusyEverythingIsOffAndClosingIsRefused()
    {
        var app = Create();
        int checks = 0;
        working = m =>
        {
            checks++;
            Assert.True(m.Busy);
            Assert.Equal(StatusKind.Working,m.StatusKind);
            Assert.All(m.Actions,a => Assert.False(a.Enabled || a.Command.CanExecute(null)));
            Assert.False(m.TryClose());
            Assert.Equal("The app is working with the watch. Wait until it has finished.",m.Notice);
            clock.Now += TimeSpan.FromSeconds(119);
            m.Tick();
            Assert.False(m.TryClose());
            clock.Now += TimeSpan.FromSeconds(1);
            m.Tick();
            Assert.StartsWith("The watch has not answered for two minutes.",m.Notice);
            Assert.True(m.TryClose());
            clock.Now -= TimeSpan.FromMinutes(1);   // As if the watch had answered a minute ago.
            m.Tick();
            Assert.Equal("",m.Notice);
        };
        Press(app,AppAction.Read);
        NoFailedCheck();
        Assert.Equal("Make a backup first.",app.Status);
        Assert.Equal(1,checks);
        working = null;
        Assert.False(app.Busy);
        Assert.Equal("",app.Notice);
        Assert.True(app.TryClose());
    }

    [Fact]
    public void NoButtonSuggestsARestartWhileACopyIsRemoved()
    {
        var app = Create();
        Press(app,AppAction.Read);
        Press(app,AppAction.BackUp);
        Press(app,AppAction.Write);
        Assert.Contains("Restart the watch",Action(app,AppAction.Write).Explanation);
        working = m => Assert.All(m.Actions,a => Assert.DoesNotContain("Restart the watch",a.Explanation));
        Press(app,AppAction.RemoveWaiting);
        NoFailedCheck();
        Assert.Equal(3,fake.Deletes);
    }

    [Fact]
    public void AWarningNotToRestartLooksDifferentFromWork()
    {
        var app = Create();
        Press(app,AppAction.Read);
        Press(app,AppAction.BackUp);
        fake.OnCreate = () => { ids.Clear(); throw new IOException("SECRET",unchecked((int)0x8007048F)); };
        Press(app,AppAction.Write);
        Assert.Equal(StatusKind.Stop,app.StatusKind);
        Assert.Equal("The copy did not finish. Do not restart the watch. Reconnect it and press Read watch.",app.Status);
        Assert.True(Action(app,AppAction.Read).IsNext);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnErrorNobodyExpectedEndsTheWorkAndAssumesTheWorst(bool invalidOperation)
    {
        var app = Create();
        Press(app,AppAction.Read);
        Press(app,AppAction.BackUp);
        after = () => throw (invalidOperation ? new InvalidOperationException("SECRET") : new FormatException("SECRET"));
        Press(app,AppAction.Write);
        Assert.False(app.Busy);
        Assert.Equal(StatusKind.Stop,app.StatusKind);
        Assert.Equal("Do not restart the watch. Reconnect it and press Read watch.",app.Status);
        Assert.DoesNotContain("SECRET",app.Details);
        Assert.False(Action(app,AppAction.Write).Enabled);
        Assert.True(Action(app,AppAction.Read).IsNext);
        after = null;
        Press(app,AppAction.Read);
        Assert.Equal(StatusKind.Info,app.StatusKind);
        Assert.Equal(["Garmin original","Copied, waiting for the restart"],app.Fonts[0].Lines);
    }

    [Fact]
    public void WorkThatNeverStartedChangesNothing()
    {
        var app = Create();
        Press(app,AppAction.Read);
        string status = app.Status;
        before = () => throw new InvalidOperationException();
        Press(app,AppAction.BackUp);
        Assert.False(app.Busy);
        Assert.Equal(status,app.Status);
        Assert.True(Action(app,AppAction.BackUp).Enabled);
    }

    [Fact]
    public void SwitchingTheLanguageChangesEverythingAndIsRemembered()
    {
        var app = Create();
        Press(app,AppAction.Read);
        Press(app,AppAction.BackUp);
        List<string?> changed = [];
        app.PropertyChanged += (_,e) => changed.Add(e.PropertyName);
        app.Georgian = true;
        Assert.Contains("",changed);   // Everything.
        Assert.Equal(Language.Georgian,new Settings(Paths.SettingsFile).Language);
        string[] texts = [app["ReadWatch"],app.Status,app.WatchLine,app.BackupLine,.. app.Fonts.SelectMany(f => f.Lines.Append(f.Name)),
            .. app.Actions.SelectMany(a => new[] { a.Label,a.Explanation })];
        Assert.All(texts,t => Assert.Contains(t,c => c is >= '\u10D0' and <= '\u10F0'));
        app.Georgian = false;
        Assert.Equal("Read watch",app["ReadWatch"]);
        Assert.Equal("SECRET, software 16.12",app.WatchLine);
        Assert.Equal("5 fonts, 27 Dec 2026, checked",app.BackupLine);
    }

    [Fact]
    public void FolderAndDetails()
    {
        var app = Create();
        Assert.Equal("None yet",app.BackupLine);
        Assert.False(app.HasBackup);
        Press(app,AppAction.Read);
        Press(app,AppAction.BackUp);
        Assert.True(app.HasBackup);
        app.OpenFolder.Execute(null);
        Assert.Equal([Paths.Backups],opened);
        app.CopyDetails.Execute(null);
        Assert.Equal(app.Details,Assert.Single(copied));
        Assert.Contains("Garmin font inspection",app.Details);
    }

    [Theory]
    [InlineData(AppAction.Write,false,4)]
    [InlineData(AppAction.Restore,true,5)]
    [InlineData(AppAction.RemoveWaiting,true,0)]
    public void TheDialogNeedsEveryTick(AppAction action, bool otherSoftware, int ticks)
    {
        bool express = false;
        var dialog = new ConfirmViewModel(Language.English,action,["Title line","Message text"],otherSoftware,() => express);
        Assert.Equal(ticks,dialog.Ticks.Count);
        Assert.Contains("Fonts: Title line, Message text.",dialog.Fonts);
        for (int i = 0; i < ticks; i++)
        {
            Assert.False(dialog.CanContinue);
            dialog.Ticks[i].Checked = true;
        }
        Assert.True(dialog.CanContinue);
        Assert.Equal(otherSoftware && ticks > 0,dialog.Warning.Length > 0);
        express = true;
        dialog.Tick();
        Assert.False(dialog.CanContinue);
        Assert.True(dialog.ExpressRunning);
        express = false;
        dialog.Tick();
        Assert.True(dialog.CanContinue);
    }
}
