using System.Collections;
using System.Reflection;
using System.Resources;
using System.Text.RegularExpressions;
using GarminGeorgian.Core;
using GarminStage.Core;

namespace GarminGeorgian.Tests;

public class AppSafetyTests
{
    private static string Source()
    {
        var app = new DirectoryInfo(Path.Combine(SyntheticFonts.Root().FullName,"app"));
        return Regex.Replace(string.Join("\n",Sources(app)),@"\s+","");
    }

    private static IEnumerable<string> Sources(DirectoryInfo directory)
    {
        foreach (var file in directory.EnumerateFiles("*.cs")) yield return File.ReadAllText(file.FullName);
        foreach (var child in directory.EnumerateDirectories())
        {
            if (child.Name.Equals("bin",StringComparison.OrdinalIgnoreCase) || child.Name.Equals("obj",StringComparison.OrdinalIgnoreCase)) continue;
            foreach (var source in Sources(child)) yield return source;
        }
    }

    [Fact]
    public void NoNetworkOrProcessControlAndOneWayToOpenForWriting()
    {
        string source = Source();
        foreach (string token in (string[])["HttpClient","System.Net","Socket","WebClient",".Kill(","CloseMainWindow",
            "CreateObjectWithPropertiesAndData","GENERIC_WRITE"])
            Assert.DoesNotContain(token,source,StringComparison.OrdinalIgnoreCase);
        Assert.Single(Regex.Matches(source,@"StagingWatch\.Open\("));
        Assert.Contains("StagingWatch.Open(id,target)",source);
    }

    // No test can see a real screen. Without this line the window was white on the owner's PC.
    [Fact]
    public void TheWindowIsDrawnWithoutTheGraphicsCard() =>
        Assert.Contains("publicApp()=>RenderOptions.ProcessRenderMode=RenderMode.SoftwareOnly;",Source());

    [Fact]
    public void OnlyTheBackupFolderAndTheProjectPageCanBeOpened()
    {
        string source = Source();
        Assert.Equal(2,Regex.Count(source,@"Process\.Start\b"));
        Assert.Contains("voidOpenFolder(stringpath){try{Process.Start(newProcessStartInfo(path){UseShellExecute=true,Verb=\"open\"})",source);
        Assert.Single(Regex.Matches(source,@"\.OpenFolder\("));
        Assert.Contains("dialogs.OpenFolder(paths.Backups)",source);
        // The browser goes online, not the app, and only to this address.
        Assert.Contains("Process.Start(newProcessStartInfo(ProjectPage){UseShellExecute=true})",source);
        Assert.Contains("conststringProjectPage=\"https://github.com/dtvaladze/Garmin-Georgian\";",source);
        Assert.Single(Regex.Matches(source,"https?://[a-z]"));
    }

    [Fact]
    public void OnlyLettersLicencesIconAndCompiledWindowsAreEmbedded()
    {
        CheckResources(typeof(Workflow).Assembly,["georgian-letters.dat"]);
        CheckResources(typeof(App).Assembly,["Noto Sans Georgian.txt","garmin-instinct-armenian.txt","GarminFenix6XArmenianAlphabet.txt",
            "georgian-for-garmin.txt","The .NET runtime.txt","The .NET runtime, third-party notices.txt","GarminGeorgian.g.resources"]);
    }

    private static void CheckResources(Assembly assembly, string[] expected)
    {
        var names = assembly.GetManifestResourceNames();
        Assert.Equal(expected.Order(StringComparer.Ordinal),names.Order(StringComparer.Ordinal));
        foreach (string name in names)
        {
            using var stream = assembly.GetManifestResourceStream(name)!;
            CheckContent(name,stream);
            if (name != "GarminGeorgian.g.resources") continue;
            stream.Position = 0;
            using var resources = new ResourceReader(stream);
            List<string> entries = [];
            foreach (DictionaryEntry item in resources)
            {
                string key = (string)item.Key;
                entries.Add(key);
                using var data = Assert.IsAssignableFrom<Stream>(item.Value);
                CheckContent(key,data);
            }
            Assert.Equal(["aboutwindow.baml","app.baml","app.ico","confirmdialog.baml","mainwindow.baml"],entries.Order(StringComparer.Ordinal));
        }
    }

    private static void CheckContent(string name, Stream stream)
    {
        byte[] data = new byte[stream.Length];
        stream.ReadExactly(data);
        Assert.False(data is [0x24,0x00,0x03,0x04,..],name);
        string hash = SyntheticFonts.Hash(data);
        Assert.DoesNotContain(StageTarget.Approved,t => t.OriginalSha256 == hash || t.BuildSha256 == hash);
    }
}
