using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using GarminGeorgian.Core;
using GarminInspect.Core;
using GarminStage.Core;
using GarminStage.Tests;

namespace GarminGeorgian.Tests;

// The real windows, off the screen. Pictures go to work/ui for a look by eye.
public class WindowTests : Workspace, IWatchAccess, IDialogs
{
    private FakeWatch fake = new(SyntheticFonts.Targets.Select(t => (t,SyntheticFonts.Original(t.Part))).ToArray());
    private readonly List<string> ids = ["watch"];
    IReadOnlyList<string> IWatchAccess.DeviceIds() => ids;
    IReadOnlyMtpSource IWatchAccess.OpenRead(string id) => fake.OpenRead();
    IStagingWatch IWatchAccess.OpenWrite(string id, StageTarget target) => fake.OpenWrite();
    Consent? IDialogs.Confirm(AppAction action, IReadOnlyList<string> fonts, bool otherSoftware) => new(otherSoftware);
    void IDialogs.OpenFolder(string path) { }
    void IDialogs.Copy(string text) { }
    void IDialogs.ShowAbout() { }

    // One window thread for all tests: WPF allows one Application per process.
    private static readonly Lazy<Dispatcher> Ui = new(() =>
    {
        var ready = new TaskCompletionSource<Dispatcher>();
        var thread = new Thread(() =>
        {
            var app = new App { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            app.InitializeComponent();
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            ready.SetResult(Dispatcher.CurrentDispatcher);
            Dispatcher.Run();
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return ready.Task.Result;
    });

    private static void OnUi(Action action)
    {
        ExceptionDispatchInfo? error = null;
        Ui.Value.Invoke(() =>
        {
            try { action(); }
            catch (Exception e) { error = ExceptionDispatchInfo.Capture(e); }
        });
        error?.Throw();
    }

    private static void Settle(Window window)
    {
        window.UpdateLayout();
        Dispatcher.CurrentDispatcher.Invoke(() => { },DispatcherPriority.ApplicationIdle);
        window.UpdateLayout();
    }

    private static void Wait(int milliseconds)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(milliseconds) };
        timer.Tick += (_,_) => { timer.Stop(); frame.Continue = false; };
        timer.Start();
        Dispatcher.PushFrame(frame);
    }

    private static void Place(Window window)
    {
        (window.WindowStartupLocation,window.Left,window.Top,window.ShowActivated,window.ShowInTaskbar) = (WindowStartupLocation.Manual,-20000,-20000,false,false);
    }

    private static IEnumerable<T> All<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root,i);
            if (child is UIElement { IsVisible: false }) continue;
            if (child is T match) yield return match;
            foreach (var inner in All<T>(child)) yield return inner;
        }
    }

    private static void NothingCutOff(Window window, string name)
    {
        foreach (var text in All<TextBlock>(window).Where(t => t.Text.Length > 0))
        {
            Assert.True(LayoutInformation.GetLayoutClip(text) == null,$"{name}: cut off: {text.Text}");
            Assert.True(text.ActualWidth > 0 && text.ActualHeight > 0,$"{name}: no room: {text.Text}");
        }
    }

    private static void Check(Window window, string name)
    {
        Settle(window);
        NothingCutOff(window,name);
        // Everything that can be pressed has a name for screen readers.
        foreach (var control in All<ButtonBase>(window).Where(b => b.Focusable && b.TemplatedParent is null or ContentPresenter))
            Assert.True(AutomationProperties.GetName(control).Length > 0 || control.Content is string { Length: > 0 } || All<TextBlock>(control).Any(t => t.Text.Length > 0),
                $"{name}: a button without a name");
        Save(window,name);
    }

    private static void Save(Window window, string name)
    {
        var content = (FrameworkElement)window.Content;
        double width = window.ActualWidth, height = content.ActualHeight + content.Margin.Top + content.Margin.Bottom;
        var picture = new DrawingVisual();
        using (var draw = picture.RenderOpen())
        {
            draw.DrawRectangle((Brush)(window.TryFindResource("ApplicationBackgroundBrush") ?? Brushes.White),null,new(0,0,width,height));
            var area = new Rect(0,0,width,height);
            draw.DrawRectangle(new VisualBrush(content) { Stretch = Stretch.None, ViewboxUnits = BrushMappingMode.Absolute, Viewbox = area },null,area);
        }
        var bitmap = new RenderTargetBitmap((int)(width * 1.5),(int)(height * 1.5),144,144,PixelFormats.Pbgra32);
        bitmap.Render(picture);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(bitmap));
        string folder = Path.Combine(SyntheticFonts.Root().FullName,"work","ui");
        Directory.CreateDirectory(folder);
        using var file = File.Create(Path.Combine(folder,name + ".png"));
        png.Save(file);
    }

    [Theory]
    [InlineData(Language.Georgian,false)]
    [InlineData(Language.Georgian,true)]
    [InlineData(Language.English,false)]
    [InlineData(Language.English,true)]
    public void TheMainWindowInEveryState(Language language, bool dark) => OnUi(() =>
    {
        Application.Current.ThemeMode = dark ? ThemeMode.Dark : ThemeMode.Light;
        string name = $"{(language == Language.Georgian ? "ka" : "en")}-{(dark ? "dark" : "light")}-";
        var settings = new Settings(Paths.SettingsFile) { Language = language };
        Action? during = null;
        var model = new MainViewModel(new Workflow(this,Paths,SyntheticFonts.Targets,TimeProvider.System),settings,TimeProvider.System,this,Paths,
            work => { during?.Invoke(); work(); return Task.CompletedTask; },post => post());
        void Press(AppAction action) => model.Actions.Single(a => a.Action == action).Command.Execute(null);
        var window = new MainWindow();
        Place(window);
        window.Show(model);
        try
        {
            foreach (double width in (double[])[window.MinWidth,680])
            {
                window.Width = width;
                Settle(window);
                NothingCutOff(window,name + width);
            }
            Check(window,name + "1-welcome");
            Press(AppAction.Read);
            Check(window,name + "2-read");
            Press(AppAction.BackUp);
            Check(window,name + "3-backed-up");
            fake.OnCreate = () => { ids.Clear(); throw new IOException("x",unchecked((int)0x8007048F)); };
            Press(AppAction.Write);
            Check(window,name + "4-stop");
            fake.OnCreate = null;
            ids.Add("watch");
            during = () => { Assert.True(model.Busy); model.TryClose(); Check(window,name + "5-working"); };
            Press(AppAction.Read);
            during = null;
            Check(window,name + "6-waiting");
            All<Expander>(window).Single().IsExpanded = true;
            Wait(600);   // It opens with an animation.
            window.Width = window.MinWidth;
            Check(window,name + "7-details-narrow");
        }
        finally { window.Close(); }
    });

    [Theory]
    [InlineData(Language.Georgian)]
    [InlineData(Language.English)]
    public void TheDialogAndTheAboutPage(Language language) => OnUi(() =>
    {
        Application.Current.ThemeMode = ThemeMode.Light;
        string prefix = language == Language.Georgian ? "ka-" : "en-";
        string[] fonts = [Texts.Get(language,TextId.TitleFont),Texts.Get(language,TextId.TextFont),Texts.Get(language,TextId.SenderFont)];
        foreach (var (action,other,express) in ((AppAction,bool,bool)[])[(AppAction.Write,false,false),(AppAction.Restore,true,true),(AppAction.RemoveWaiting,false,false)])
        {
            var dialog = new ConfirmDialog(new(language,action,fonts,other,() => express));
            Place(dialog);
            dialog.Show();
            var buttons = All<Button>(dialog).ToArray();
            Assert.Equal((true,true),(buttons[0].IsDefault,buttons[0].IsCancel));
            Assert.Equal(action == AppAction.RemoveWaiting,buttons[1].IsEnabled);
            foreach (var box in All<CheckBox>(dialog)) box.IsChecked = true;
            Settle(dialog);
            Assert.Equal(!express,buttons[1].IsEnabled);
            Check(dialog,prefix + "dialog-" + action);
            dialog.Close();
        }
        var about = new AboutWindow(language);
        Place(about);
        about.Show();
        Check(about,prefix + "about");
        string licences = All<TextBox>(about).Single().Text;
        Assert.Contains("SIL OPEN FONT LICENSE Version 1.1",licences);
        foreach (string part in (string[])["garmin-instinct-armenian\n","GarminFenix6XArmenianAlphabet\n","georgian-for-garmin\n","The .NET runtime\n",".NET Foundation"])
            Assert.Contains(part,licences);
        string all = string.Join("\n",All<TextBlock>(about).Select(t => new System.Windows.Documents.TextRange(t.ContentStart,t.ContentEnd).Text));
        foreach (var id in (TextId[])[TextId.AboutPurpose,TextId.AboutUnofficial,TextId.AboutPrivacy,TextId.AboutProject,TextId.AboutLicences])
            Assert.Contains(Texts.Get(language,id),all);
        Assert.Equal("github.com/dtvaladze/Garmin-Georgian",about.ProjectAddress.Text);
        about.Close();
        Application.Current.ThemeMode = ThemeMode.Dark;
        about = new AboutWindow(language);
        Place(about);
        about.Show();
        Check(about,prefix + "about-dark");
        // A small screen: the text scrolls and Close stays in reach.
        Assert.Equal(SystemParameters.WorkArea.Height,about.MaxHeight);
        about.MaxHeight = 400;
        Settle(about);
        var close = about.CloseButton;
        Assert.InRange(close.TranslatePoint(new(0,close.ActualHeight),about).Y,1,400);
        about.Close();
        Application.Current.ThemeMode = ThemeMode.Light;
    });
}
