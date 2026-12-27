using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using GarminGeorgian.Core;

namespace GarminGeorgian;

public partial class AboutWindow : Window
{
    private const string ProjectPage = "https://github.com/dtvaladze/Garmin-Georgian";

    internal AboutWindow(Language language)
    {
        InitializeComponent();
        MaxHeight = SystemParameters.WorkArea.Height;
        Heading.Text = "Garmin Georgian " + typeof(AboutWindow).Assembly.GetName().Version!.ToString(3);
        Purpose.Text = Texts.Get(language,TextId.AboutPurpose);
        Unofficial.Text = Texts.Get(language,TextId.AboutUnofficial);
        Privacy.Text = Texts.Get(language,TextId.AboutPrivacy);
        Project.Text = Texts.Get(language,TextId.AboutProject);
        ProjectAddress.Text = ProjectPage["https://".Length..];
        Licences.Text = Texts.Get(language,TextId.AboutLicences);
        CloseButton.Content = Texts.Get(language,TextId.Close);
        LicenceText.Text = string.Join("\n\n",typeof(AboutWindow).Assembly.GetManifestResourceNames().Where(n => n.EndsWith(".txt")).Order().Select(Read));
        AutomationProperties.SetName(LicenceText,Licences.Text);
    }

    private void OpenProjectPage(object sender, RoutedEventArgs e)
    {
        try { Process.Start(new ProcessStartInfo(ProjectPage) { UseShellExecute = true })?.Dispose(); }
        catch (System.ComponentModel.Win32Exception) { }   // No browser. The address can be read in the window.
    }

    private static string Read(string name)
    {
        using var reader = new StreamReader(typeof(AboutWindow).Assembly.GetManifestResourceStream(name)!);
        return Path.GetFileNameWithoutExtension(name) + "\n\n" + reader.ReadToEnd().Trim();
    }
}
