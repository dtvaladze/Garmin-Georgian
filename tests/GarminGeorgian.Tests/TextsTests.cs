using System.Globalization;
using System.Text.RegularExpressions;
using GarminGeorgian.Core;

namespace GarminGeorgian.Tests;

public class TextsTests
{
    public static TheoryData<TextId> Ids => new(Enum.GetValues<TextId>());
    private static readonly object[] Values = ["a","b","c"];

    [Theory]
    [MemberData(nameof(Ids))]
    public void EveryTextExistsInBothLanguages(TextId id)
    {
        string georgian = Texts.Raw(Language.Georgian,id), english = Texts.Raw(Language.English,id);
        static string[] Places(string text) => Regex.Matches(text,@"\{(\d)[^}]*\}").Select(m => m.Groups[1].Value).Distinct().Order().ToArray();
        Assert.Equal(Places(english),Places(georgian));
        Assert.Contains(georgian,c => c is >= '\u10D0' and <= '\u10F0');
        // Capital Georgian letters are missing from many Windows fonts.
        Assert.DoesNotContain(georgian,c => c is >= '\u1C90' and <= '\u1CBF');
        Assert.DoesNotContain(english,c => c is >= '\u10A0' and <= '\u10FF');
        foreach (string text in (string[])[georgian,english])
        {
            Assert.Equal(text.Trim(),text);
            Assert.DoesNotMatch(@"(?i)\bSHA\b|\bMTP\b|\.tmp|\.fnt|\bhandle\b|\bhash\b|006-D|  ",text);
        }
        Assert.NotEmpty(Texts.Get(Language.Georgian,id,Values));
    }

    [Fact]
    public void TheWordingThatKeepsAWatchSafe()
    {
        void English(TextId id, string text) => Assert.Equal(text,Texts.Get(Language.English,id));
        English(TextId.RestartNow,"Done. Unplug the watch and restart it: hold CTRL until it turns off, then hold CTRL again.");
        English(TextId.ReconnectAndRead,"Do not restart the watch. Reconnect it and press Read watch.");
        English(TextId.KeepChargingAndAsk,"Do not restart the watch. Leave it on the charger and send the details to the person who gave you this app, or report them on the project page (see About).");
        English(TextId.UnknownFont,"Garmin changed a font. This app needs a new version.");
        English(TextId.WatchBusy,"Close Garmin Express and Explorer, unplug, reconnect, try again.");
        English(TextId.OtherSoftware,"This software version is untested. The fonts are the known ones.");
        English(TextId.SafeToUnplug,"It is safe to unplug the watch.");
    }

    [Theory]
    [InlineData("ka-GE",Language.Georgian)]
    [InlineData("ka",Language.Georgian)]
    [InlineData("en-US",Language.English)]
    [InlineData("de-DE",Language.English)]
    public void FollowsTheLanguageOfWindows(string culture, Language language) =>
        Assert.Equal(language,Texts.Default(new CultureInfo(culture)));

    [Fact]
    public void ValuesFollowTheChosenLanguageNotWindows()
    {
        var before = CultureInfo.CurrentCulture;
        try
        {
            foreach (string culture in (string[])["ka-GE","en-US"])
            {
                CultureInfo.CurrentCulture = new CultureInfo(culture);
                Assert.Equal("Instinct 3, software 16.12",Texts.Get(Language.English,TextId.WatchLine,"Instinct 3","16.12"));
                var day = new DateTimeOffset(2026,12,27,1,0,0,TimeSpan.Zero);
                Assert.Equal("64 fonts, 27 Dec 2026, checked",Texts.Get(Language.English,TextId.BackupLine,64,day));
                Assert.Contains("2026",Texts.Get(Language.Georgian,TextId.BackupLine,64,day));
                Assert.Contains("დეკ",Texts.Get(Language.Georgian,TextId.BackupLine,64,day));
            }
        }
        finally { CultureInfo.CurrentCulture = before; }
    }
}
