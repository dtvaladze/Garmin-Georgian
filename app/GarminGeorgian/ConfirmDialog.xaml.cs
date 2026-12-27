using System.Windows;
using System.Windows.Threading;

namespace GarminGeorgian;

public partial class ConfirmDialog : Window
{
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly ConfirmViewModel model;

    internal ConfirmDialog(ConfirmViewModel model)
    {
        InitializeComponent();
        DataContext = this.model = model;
        timer.Tick += (_,_) => model.Tick();
        Loaded += (_,_) => timer.Start();
        Closed += (_,_) => timer.Stop();
    }

    private void OnContinue(object sender, RoutedEventArgs e)
    {
        model.Tick();   // Garmin Express may have started within the last second.
        if (model.CanContinue) DialogResult = true;
    }
}
