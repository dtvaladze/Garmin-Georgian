using GarminGeorgian.Core;
using GarminInspect.Core;
using GarminStage.Core;
using GarminStage.Tests;

namespace GarminGeorgian.Tests;

public class BackupStoreTests : Workspace
{
    private static readonly DateTimeOffset Now = new(2026,12,27,9,5,3,TimeSpan.FromHours(4));
    private readonly BackupStore store;
    public BackupStoreTests() => store = new(Paths,SyntheticFonts.Targets);

    private static FakeWatch Watch(params string[] georgian) => new(SyntheticFonts.Targets
        .Select(t => (t,georgian.Contains(t.Part) ? SyntheticFonts.Georgian(t.Part) : SyntheticFonts.Original(t.Part))).ToArray());

    [Fact]
    public void HoldsEveryFontTheSumsAndTheReport()
    {
        var backup = store.Create(Watch().OpenRead(),Now);
        Assert.Equal("2026-12-27 09-05-03",Path.GetFileName(backup.Folder));
        Assert.Equal((Now.ToUniversalTime(),5,true),(backup.Utc,backup.Fonts,backup.Complete));
        Assert.Equal(["READ ME.txt","backup.json","fonts","report.json","report.md"],
            Directory.GetFileSystemEntries(backup.Folder).Select(Path.GetFileName).Order(StringComparer.Ordinal));
        foreach (var target in SyntheticFonts.Targets)
        {
            Assert.Equal(SyntheticFonts.Original(target.Part),File.ReadAllBytes(Path.Combine(backup.Folder,"fonts",target.Part + ".fnt")));
            Assert.Equal(SyntheticFonts.Original(target.Part),store.Original(target));
        }
        Assert.Equal([backup],store.List());
        // The report names the model, which the fake calls SECRET, but never the unit ID.
        Assert.All(Directory.GetFiles(backup.Folder),f => Assert.DoesNotContain("UNITSECRET",File.ReadAllText(f)));
    }

    [Fact]
    public void NeverOverwritesAnEarlierBackup()
    {
        var first = store.Create(Watch().OpenRead(),Now);
        var second = store.Create(Watch().OpenRead(),Now);
        Assert.Equal("2026-12-27 09-05-03 (2)",Path.GetFileName(second.Folder));
        var later = store.Create(Watch().OpenRead(),Now.AddMinutes(1));
        Assert.Equal(later,store.List()[0]);
        Assert.Equal(3,store.List().Count);
        Assert.True(Directory.Exists(first.Folder));
    }

    [Fact]
    public void GetsTheOriginalsBackFromGeorgianFonts()
    {
        var backup = store.Create(Watch(SyntheticFonts.Parts).OpenRead(),Now);
        Assert.Equal(SyntheticFonts.Parts.Order(),Directory.GetFiles(Path.Combine(backup.Folder,"originals")).Select(Path.GetFileNameWithoutExtension).Order());
        Assert.All(SyntheticFonts.Targets,t => Assert.Equal(SyntheticFonts.Original(t.Part),store.Original(t)));
    }

    [Fact]
    public void AnUnknownFontIsBackedUpButIsNoOriginal()
    {
        var watch = Watch();
        watch.Put(FakeWatch.Imported,SyntheticFonts.Title + ".fnt",[1,2,3],hidden:true);
        var backup = store.Create(watch.OpenRead(),Now);
        Assert.True(File.Exists(Path.Combine(backup.Folder,"fonts",SyntheticFonts.Title + ".fnt")));
        Assert.Null(store.Original(SyntheticFonts.Target(SyntheticFonts.Title)));
        Assert.NotNull(store.Original(SyntheticFonts.Target(SyntheticFonts.Text)));
    }

    [Fact]
    public void ADamagedOriginalIsSkippedForAnOlderGoodOne()
    {
        var target = SyntheticFonts.Target(SyntheticFonts.Title);
        store.Create(Watch().OpenRead(),Now);
        string newest = Path.Combine(store.Create(Watch().OpenRead(),Now.AddDays(1)).Folder,"fonts",target.Part + ".fnt");
        byte[] bytes = File.ReadAllBytes(newest);
        bytes[100] ^= 1;
        File.WriteAllBytes(newest,bytes);
        Assert.Equal(SyntheticFonts.Original(target.Part),store.Original(target));
        Directory.Delete(store.List()[1].Folder,true);
        Assert.Null(store.Original(target));
    }

    [Fact]
    public void MissingOrBrokenDescriptionsAreNoBackupsButOriginalsStillCount()
    {
        Assert.Empty(store.List());
        Assert.Null(store.Original(SyntheticFonts.Targets[0]));
        var first = store.Create(Watch().OpenRead(),Now);
        foreach (string text in (string[])["","{","[]","null","{\"utc\":\"x\"}"])
        {
            File.WriteAllText(Path.Combine(first.Folder,"backup.json"),text);
            Assert.Empty(store.List());
        }
        File.Delete(Path.Combine(first.Folder,"backup.json"));
        Assert.Empty(store.List());
        Assert.NotNull(store.Original(SyntheticFonts.Targets[0]));
    }

    [Fact]
    public void AFontFromAnotherModelIsNoOriginal()
    {
        var watch = Watch();
        watch.Manifest("006-B4586-00");
        Assert.True(store.Create(watch.OpenRead(),Now).Complete);
        Assert.All(SyntheticFonts.Targets,t => Assert.Null(store.Original(t)));
        store.Create(Watch().OpenRead(),Now);
        Assert.All(SyntheticFonts.Targets,t => Assert.NotNull(store.Original(t)));
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("changed")]
    [InlineData("recovered")]
    [InlineData("sums")]
    [InlineData("empty sums")]
    [InlineData("double sums")]
    public void ADamagedBackupIsNotCalledChecked(string how)
    {
        string folder = store.Create(Watch(SyntheticFonts.Text).OpenRead(),Now).Folder;
        Assert.True(Assert.Single(store.List()).Complete);
        string title = Path.Combine(folder,"fonts",SyntheticFonts.Title + ".fnt");
        switch (how)
        {
            case "missing": File.Delete(Path.Combine(folder,"fonts","006-D4321-01.fnt")); break;
            case "changed": File.WriteAllBytes(title,[.. File.ReadAllBytes(title)[..^1],0xEE]); break;
            case "recovered": File.Delete(Path.Combine(folder,"originals",SyntheticFonts.Text + ".fnt")); break;
            case "empty sums": File.WriteAllText(Path.Combine(folder,"fonts","SHA256SUMS"),""); break;
            case "double sums": File.AppendAllLines(Path.Combine(folder,"fonts","SHA256SUMS"),File.ReadAllLines(Path.Combine(folder,"fonts","SHA256SUMS"))); break;
            case "sums": File.Delete(Path.Combine(folder,"fonts","SHA256SUMS")); break;
        }
        Assert.False(Assert.Single(store.List()).Complete);
    }

    [Fact]
    public void AnUnreadableFontMakesItIncomplete()
    {
        var watch = Watch();
        watch.ReadFailure = h => h == 7 ? new IOException("SECRET") : null;
        var backup = store.Create(watch.OpenRead(),Now);
        Assert.Equal((4,false),(backup.Fonts,backup.Complete));
        Assert.Equal([backup],store.List());
    }

    [Theory]
    [InlineData("no fonts")]
    [InlineData("manifest")]
    public void AFailedBackupLeavesNothingBehind(string fault)
    {
        var watch = Watch();
        watch.ReadFailure = h => (h == FakeWatch.Xml) == (fault == "manifest") ? new IOException("SECRET",unchecked((int)0x8007048F)) : null;
        Assert.ThrowsAny<Exception>(() => store.Create(watch.OpenRead(),Now));
        Assert.Equal(["Backups"],Everything());
        Assert.Empty(store.List());
    }

    [Fact]
    public void AFileInThePlaceOfTheFolderIsAnError()
    {
        Directory.CreateDirectory(Paths.Root);
        File.WriteAllText(Paths.Backups,"x");
        Assert.ThrowsAny<IOException>(() => store.Create(Watch().OpenRead(),Now));
        Assert.Empty(store.List());
        Assert.Null(store.Original(SyntheticFonts.Targets[0]));
    }

    [Fact]
    public void AnInterruptedBackupIsNeverUsedAndGoesAway()
    {
        string stale = Path.Combine(Paths.Backups,"2026-12-26 10-00-00.partial");
        Directory.Move(store.Create(Watch().OpenRead(),Now).Folder,stale);
        Assert.Empty(store.List());
        Assert.Null(store.Original(SyntheticFonts.Targets[0]));
        store.Create(Watch().OpenRead(),Now);
        Assert.False(Directory.Exists(stale));
        Assert.Single(store.List());
    }
}
