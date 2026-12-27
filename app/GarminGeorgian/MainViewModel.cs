using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Input;
using GarminGeorgian.Core;

namespace GarminGeorgian;

internal sealed record Consent(bool OtherSoftware);

internal interface IDialogs
{
    Consent? Confirm(AppAction action, IReadOnlyList<string> fonts, bool otherSoftware);   // Null: the user said no.
    void OpenFolder(string path);
    void Copy(string text);
    void ShowAbout();
}

// Stop is for "do not restart the watch". Nothing else may look like it.
internal enum StatusKind { Info, Working, Good, Warning, Stop }

internal sealed class Command(Action run, Func<bool>? can = null) : ICommand
{
    public event EventHandler? CanExecuteChanged;
    public bool CanExecute(object? parameter) => can?.Invoke() ?? true;
    public void Execute(object? parameter) => run();
    public void Refresh() => CanExecuteChanged?.Invoke(this,EventArgs.Empty);
}

internal abstract class Observable : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    protected void Raise([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this,new(name));
    protected void RaiseAll() => Raise("");
}

internal sealed record FontViewModel(string Name, IReadOnlyList<string> Lines, bool IsGeorgian);

internal sealed class ActionViewModel : Observable
{
    public ActionViewModel(AppAction action, Action run)
    {
        Action = action;
        Command = new(run,() => Enabled);
    }

    public AppAction Action { get; }
    public Command Command { get; }
    public string Label { get; private set; } = "";
    public string Explanation { get; private set; } = "";
    public bool Enabled { get; private set; }
    public bool Visible { get; private set; }
    public bool IsNext { get; private set; }

    public void Set(string label, string explanation, bool enabled, bool visible, bool next)
    {
        (Label,Explanation,Enabled,Visible,IsNext) = (label,explanation,enabled,visible,next);
        RaiseAll();
        Command.Refresh();
    }
}

internal sealed class MainViewModel : Observable
{
    private static readonly TimeSpan Silence = TimeSpan.FromMinutes(2);
    private readonly Workflow workflow;
    private readonly Settings settings;
    private readonly TimeProvider time;
    private readonly IDialogs dialogs;
    private readonly AppPaths paths;
    private readonly Func<Action,Task> work;
    private readonly Action<Action> post;
    private Language language;
    private TextId? notice;
    private Message message;
    private AppState state;

    // work: runs something on the device thread. post: runs something on the window's thread.
    public MainViewModel(Workflow workflow, Settings settings, TimeProvider time, IDialogs dialogs, AppPaths paths, Func<Action,Task> work, Action<Action> post)
    {
        (this.workflow,this.settings,this.time,this.dialogs,this.paths,this.work,this.post) = (workflow,settings,time,dialogs,paths,work,post);
        language = settings.Language ?? Texts.Default(System.Globalization.CultureInfo.CurrentUICulture);
        (message,state) = (workflow.Status,workflow.State);
        Actions =
        [
            new(AppAction.Read,() => Run(workflow.Read)), new(AppAction.BackUp,() => Run(workflow.BackUp)),
            new(AppAction.Write,() => Ask(AppAction.Write,workflow.Write)), new(AppAction.Restore,() => Ask(AppAction.Restore,workflow.Restore)),
            new(AppAction.RemoveWaiting,() => Ask(AppAction.RemoveWaiting,_ => workflow.RemoveWaiting()))
        ];
        OpenFolder = new(() => dialogs.OpenFolder(paths.Backups));
        CopyDetails = new(() => dialogs.Copy(Details));
        About = new(dialogs.ShowAbout);
        workflow.Changed += Take;
        Refresh();
    }

    public IReadOnlyList<ActionViewModel> Actions { get; }
    public IReadOnlyList<FontViewModel> Fonts { get; private set; } = [];
    public Command OpenFolder { get; }
    public Command CopyDetails { get; }
    public Command About { get; }
    public bool Busy { get; private set; }
    public string Details { get; private set; } = "";
    public Language Language => language;
    public string this[string id] => Text(Enum.Parse<TextId>(id));
    public string Status => Texts.Get(language,message);
    public string Notice => notice is { } id ? Text(id) : "";
    public bool HasBackup => state.Backups.Count > 0;

    public bool Georgian
    {
        get => language == Language.Georgian;
        set
        {
            language = value ? Language.Georgian : Language.English;
            settings.Language = language;
            Refresh();
        }
    }

    public bool English
    {
        get => !Georgian;
        set => Georgian = !value;
    }

    public StatusKind StatusKind => Busy ? StatusKind.Working : message switch
    {
        { DoNotUnplug: true } => StatusKind.Stop,
        { Id: TextId.Finished or TextId.BackupDone or TextId.Removed or TextId.RestartNow or TextId.RestartThenAgain } => StatusKind.Good,
        { Id: TextId.Welcome or TextId.Ready or TextId.BackUpFirst or TextId.RestartToLoad or TextId.OtherModel } => StatusKind.Info,
        _ => StatusKind.Warning
    };

    public string WatchLine => state.Reading is { } reading ? Text(TextId.WatchLine,reading.ModelName ?? "?",reading.Software ?? "?") : Text(TextId.NotRead);
    public string BackupLine => state.Backups is [var newest,..]
        ? Text(newest.Complete ? TextId.BackupLine : TextId.BackupIncompleteLine,newest.Fonts,newest.Utc.ToLocalTime()) : Text(TextId.NoBackup);

    private string Text(TextId id, params object[] values) => Texts.Get(language,id,values);

    // On the device thread: the workflow's values belong to this moment, so they are taken now and shown later.
    private void Take()
    {
        var (newMessage,newState,newDetails) = (workflow.Status,workflow.State,workflow.Details);
        post(() =>
        {
            (message,state,Details) = (newMessage,newState,newDetails);
            Refresh();
        });
    }

    private void Refresh()
    {
        Fonts = state.Reading is not { RightModel: true } reading ? [] : reading.Fonts.Select(f =>
        {
            List<string> lines = [Text(f.State switch { FontState.Original => TextId.Original, FontState.Georgian => TextId.Georgian, _ => TextId.Unknown })];
            if (f.Waiting != WaitingState.None)
                lines.Add(Text(f.Waiting switch
                {
                    WaitingState.Incomplete or WaitingState.Unconfirmed => TextId.IncompleteCopy, WaitingState.Foreign => TextId.OtherFileWaiting, _ => TextId.WaitingForRestart
                }));
            return new FontViewModel(Text(Workflow.Name(f.Target)),lines,f.State == FontState.Georgian);
        }).ToArray();

        var next = Next();
        foreach (var action in Actions)
        {
            var (label,explanation) = action.Action switch
            {
                AppAction.Read => (TextId.ReadWatch,TextId.ExplainRead), AppAction.BackUp => (TextId.BackUp,TextId.ExplainBackUp),
                AppAction.Write => (TextId.WriteGeorgian,TextId.ExplainWrite), AppAction.Restore => (TextId.Restore,TextId.ExplainRestore),
                _ => (TextId.RemoveWaiting,TextId.ExplainRemove)
            };
            var (enabled,reason) = Rules.For(action.Action,state);
            // While the app works, no button may tell the user to restart the watch.
            action.Set(Text(label),Text(Busy ? explanation : reason ?? explanation),enabled && !Busy,
                action.Action != AppAction.RemoveWaiting || enabled || reason is TextId.Protected or TextId.BackUpFirst,!Busy && action.Action == next);
        }
        RaiseAll();
    }

    // The step the user most likely wants now.
    private AppAction Next()
    {
        if (state.Reading == null || state.Unfinished.Count > 0 && message.Id == TextId.ReconnectAndRead) return AppAction.Read;
        return Rules.For(AppAction.Write,state).Reason switch
        {
            null => AppAction.Write, TextId.BackUpFirst or TextId.OtherModel => AppAction.BackUp, TextId.RemoveFirst => AppAction.RemoveWaiting, _ => AppAction.Read
        };
    }

    private void Ask(AppAction action, Action<bool> run)
    {
        if (Busy || state.Reading is not { } reading) return;
        var fonts = Rules.Next(action,reading).Select(t => Text(Workflow.Name(t))).ToArray();
        bool other = action != AppAction.RemoveWaiting && !reading.KnownSoftware;
        if (dialogs.Confirm(action,fonts,other) is not { } consent || other && !consent.OtherSoftware) return;
        Run(() => run(consent.OtherSoftware));
    }

    private async void Run(Action action)
    {
        if (Busy) return;
        Busy = true;
        notice = null;
        Refresh();
        var before = workflow.Status;
        try { await work(action); }
        // The rules changed between the click and the start. The buttons then show why.
        catch (InvalidOperationException) when (ReferenceEquals(before,workflow.Status)) { }
        catch (Exception e) { workflow.BrokeOff(e); }
        Busy = false;
        notice = null;
        Take();
    }

    private bool Silent => time.GetUtcNow() - workflow.LastAnswer >= Silence;

    // Every few seconds, from the window's timer.
    public void Tick()
    {
        TextId? now = Busy && Silent ? TextId.NotAnswering : notice == TextId.NotAnswering ? null : notice;
        if (now == notice) return;
        notice = now;
        Raise(nameof(Notice));
    }

    public bool TryClose()
    {
        if (!Busy || Silent) return true;
        notice = TextId.CannotClose;
        Raise(nameof(Notice));
        return false;
    }
}
