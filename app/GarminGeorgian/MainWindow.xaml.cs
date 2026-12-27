using System.ComponentModel;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Threading;

namespace GarminGeorgian;

// A picture from an icon font. Screen readers skip it: the text beside it says everything.
internal sealed class Symbol : TextBlock
{
    protected override AutomationPeer? OnCreateAutomationPeer() => null;
}

public partial class MainWindow : Window
{
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(2) };
    private string announced = "";

    public MainWindow()
    {
        InitializeComponent();
        MaxHeight = SystemParameters.WorkArea.Height;
        timer.Tick += (_,_) => Model.Tick();
        Closing += (_,e) => e.Cancel = !Model.TryClose();
        Closed += (_,_) => timer.Stop();
    }

    internal MainViewModel Model => (MainViewModel)DataContext;

    internal void Show(MainViewModel model)
    {
        DataContext = model;
        model.PropertyChanged += Announce;
        timer.Start();
        Show();
    }

    // Screen readers read a live region only when they are told that it changed.
    private void Announce(object? sender, PropertyChangedEventArgs e)
    {
        string now = Model.Status + Model.Notice;
        if (now == announced) return;
        announced = now;
        foreach (TextBlock text in (TextBlock[])[StatusText,NoticeText])
            UIElementAutomationPeer.FromElement(text)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }
}
