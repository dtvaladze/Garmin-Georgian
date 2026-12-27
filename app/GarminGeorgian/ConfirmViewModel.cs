using GarminGeorgian.Core;

namespace GarminGeorgian;

internal sealed class TickViewModel(string text, Action changed) : Observable
{
    private bool isChecked;
    public string Text => text;
    public bool Checked
    {
        get => isChecked;
        set
        {
            isChecked = value;
            Raise();
            changed();
        }
    }
}

internal sealed class ConfirmViewModel : Observable
{
    private readonly Func<bool> expressRunning;

    public ConfirmViewModel(Language language, AppAction action, IReadOnlyList<string> fonts, bool otherSoftware, Func<bool> expressRunning)
    {
        this.expressRunning = expressRunning;
        string Text(TextId id, params object[] values) => Texts.Get(language,id,values);
        (Title,Continue) = action switch
        {
            AppAction.Write => (Text(TextId.ConfirmWrite),Text(TextId.WriteGeorgian)),
            AppAction.Restore => (Text(TextId.ConfirmRestore),Text(TextId.Restore)),
            _ => (Text(TextId.ConfirmRemove),Text(TextId.RemoveWaiting))
        };
        Fonts = Text(TextId.ConfirmFonts,string.Join(", ",fonts)) + " " + Text(TextId.StayConnected);
        Cancel = Text(TextId.Cancel);
        Express = Text(TextId.ExpressRunning);
        bool copies = action != AppAction.RemoveWaiting;
        Warning = copies && otherSoftware ? Text(TextId.OtherSoftware) : "";
        TextId[] ticks = !copies ? [] : [TextId.TickSynced,TextId.TickBattery,TextId.TickExpress,TextId.TickUpdates,.. otherSoftware ? new[] { TextId.TickOtherSoftware } : []];
        Ticks = ticks.Select(id => new TickViewModel(Text(id),() => Raise(nameof(CanContinue)))).ToArray();
        ExpressRunning = expressRunning();
    }

    public string Title { get; }
    public string Fonts { get; }
    public string Warning { get; }
    public string Express { get; }
    public string Continue { get; }
    public string Cancel { get; }
    public IReadOnlyList<TickViewModel> Ticks { get; }
    public bool ExpressRunning { get; private set; }
    public bool CanContinue => !ExpressRunning && Ticks.All(t => t.Checked);

    // Once a second while the dialog is open.
    public void Tick()
    {
        ExpressRunning = expressRunning();
        Raise(nameof(ExpressRunning));
        Raise(nameof(CanContinue));
    }
}
