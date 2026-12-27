using System.Diagnostics;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using GarminGeorgian.Core;
using GarminStage.Core;

namespace GarminGeorgian;

public partial class App : Application
{
    private SingleInstance? instance;
    private DeviceThread? thread;
    private MainViewModel? model;

    // On the owner's PC this window stayed white when the graphics card drew it, and so did a tiny test program (2026-12-27).
    // This window is small and still, so the processor can draw it everywhere.
    public App() => RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        // Two copies of the app could copy to one watch at the same time.
        instance = SingleInstance.Claim("GarminGeorgian",() => Dispatcher.BeginInvoke(ShowWindow));
        if (instance == null)
        {
            Shutdown();
            return;
        }
        // An error in the window must not end a copy that is running.
        DispatcherUnhandledException += (_,error) => error.Handled = model is { Busy: true };
        SessionEnding += (_,ending) => ending.Cancel = model is { Busy: true };

        var paths = AppPaths.Default;
        thread = new();
        var window = new MainWindow();
        var workflow = new Workflow(new WindowsWatchAccess(),paths,StageTarget.Approved,TimeProvider.System);
        model = new(workflow,new Settings(paths.SettingsFile),TimeProvider.System,new Dialogs(window),paths,
            work => thread.Run(() =>
            {
                using var awake = new StayAwake();
                work();
            }),
            action => Dispatcher.BeginInvoke(action));
        window.Show(model);
        MainWindow = window;
    }

    private void ShowWindow()
    {
        if (MainWindow is not { } window) return;
        if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
        window.Activate();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        // A watch that never answers leaves its thread waiting. It ends with the program, and only then may the app start again.
        if (model is not { Busy: true })
        {
            thread?.Dispose();
            instance?.Dispose();
        }
        base.OnExit(e);
    }

    private sealed class Dialogs(MainWindow window) : IDialogs
    {
        public Consent? Confirm(AppAction action, IReadOnlyList<string> fonts, bool otherSoftware)
        {
            var dialog = new ConfirmDialog(new(window.Model.Language,action,fonts,otherSoftware,GarminExpress.IsRunning)) { Owner = window };
            return dialog.ShowDialog() == true ? new(otherSoftware) : null;
        }

        public void OpenFolder(string path)
        {
            try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true, Verb = "open" })?.Dispose(); }
            catch (System.ComponentModel.Win32Exception) { }   // The folder was deleted a moment ago.
        }

        public void Copy(string text)
        {
            try { Clipboard.SetText(text); }
            catch (System.Runtime.InteropServices.COMException) { }   // Another program holds the clipboard.
        }

        public void ShowAbout() => new AboutWindow(window.Model.Language) { Owner = window }.ShowDialog();
    }
}
