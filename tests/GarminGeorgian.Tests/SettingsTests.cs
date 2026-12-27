using GarminGeorgian.Core;

namespace GarminGeorgian.Tests;

public class SettingsTests : Workspace
{
    [Fact]
    public void RemembersTheLanguage()
    {
        Assert.Null(new Settings(Paths.SettingsFile).Language);
        foreach (var language in (Language[])[Language.Georgian,Language.English])
        {
            new Settings(Paths.SettingsFile).Language = language;
            Assert.Equal(language,new Settings(Paths.SettingsFile).Language);
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("{")]
    [InlineData("{\"language\":\"Klingon\"}")]
    [InlineData("{\"language\":7}")]
    [InlineData("null")]
    public void AnUnreadableFileIsNoError(string text)
    {
        Directory.CreateDirectory(Paths.Root);
        File.WriteAllText(Paths.SettingsFile,text);
        Assert.Null(new Settings(Paths.SettingsFile).Language);
    }

    [Fact]
    public void ALanguageThatCannotBeSavedStillApplies()
    {
        Directory.CreateDirectory(Paths.SettingsFile);   // A folder in its place.
        var settings = new Settings(Paths.SettingsFile) { Language = Language.Georgian };
        Assert.Equal(Language.Georgian,settings.Language);
    }

    [Fact]
    public void FilesStayOutOfDocuments()
    {
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        Assert.Equal(Path.Combine(local,"GarminGeorgian"),AppPaths.Default.Root);
        Assert.Equal(Path.Combine(local,"GarminGeorgian","Logs","log.jsonl"),AppPaths.Default.LogFile);
    }
}
