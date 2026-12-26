using GarminInspect.Core;

namespace GarminInspect.Tests;

public class CliTests
{
    private const string Garmin = @"\\?\usb#vid_091e&pid_4e77#SECRET";
    private const string Other = @"\\?\usb#vid_1248&pid_1234#SECRET";

    [Theory]
    [InlineData("--help",0,0,0)]
    [InlineData("--bad",1,0,0)]
    [InlineData("devices",0,1,1)]
    [InlineData("devices",2,1,0)]
    [InlineData("devices",3,1,2)]
    [InlineData("inspect",2,1,0)]
    [InlineData("inspect",3,1,2)]
    public void NoSession(string command, int expected, int calls, int watches)
    {
        int lists = 0, opens = 0;
        using var output = new StringWriter();
        int code = Cli.Run([command],DateTimeOffset.UnixEpoch, () =>
        {
            lists++;
            return [Other, .. Enumerable.Repeat(Garmin,watches)];
        }, _ =>
        {
            opens++;
            throw new InvalidOperationException();
        },output,output);
        Assert.Equal(expected,code);
        Assert.Equal(calls,lists);
        Assert.Equal(0,opens);
        Assert.DoesNotContain("SECRET",output.ToString());
        Assert.DoesNotContain("1234",output.ToString());
        if (command == "devices" && watches > 0)
            Assert.Contains("4E77",output.ToString());
    }

    [Fact]
    public void ExternalDataErrorsAreScrubbed()
    {
        var injected = new InvalidDataException("SECRET");
        var error = Cli.Error(injected);
        Assert.Equal(5,error.Code);
        Assert.DoesNotContain("SECRET",error.Message);
    }

    [Fact]
    public void GenericDiagnosticsAreFixedWithinEachFailureCategory()
    {
        // The number is Windows' own error code, never device data, and tells failures apart.
        Assert.Equal(Cli.Error(new IOException("A",unchecked((int)0x80004005))),
            Cli.Error(new IOException("B",unchecked((int)0x80004005))));
        Assert.EndsWith(" (0x80004006)",Cli.Error(new IOException("SECRET",unchecked((int)0x80004006))).Message);
        Assert.Equal((4,Cli.Busy + " (0x80070005)"),Cli.Error(new UnauthorizedAccessException("SECRET")));
    }

    [Fact]
    public void UnfinishedTransferShowsWindowsErrorNumber() =>
        Assert.Equal((5,"Invalid or ambiguous device data. Unfinished transfer. (0x8007001F)"),
            Cli.Error(new DeviceDataException("Unfinished transfer.") { WindowsError = unchecked((int)0x8007001F) }));

    [Fact]
    public void RunScrubsDataErrorsFromCallbacks()
    {
        using var output = new StringWriter();
        int code = Cli.Run(["inspect"],DateTimeOffset.UnixEpoch, () => [Garmin],
            _ => throw new InvalidDataException("SECRET"),output,output);
        Assert.Equal(5,code);
        Assert.DoesNotContain("SECRET",output.ToString());
    }

    [Fact]
    public void OpenDenialIsScrubbedAndNeverRetried()
    {
        int opens = 0;
        using var output = new StringWriter();
        int code = Cli.Run(["inspect","--export-fonts"],DateTimeOffset.UnixEpoch, () => [Other,Garmin], id =>
        {
            opens++;
            Assert.Equal(Garmin,id);
            throw new UnauthorizedAccessException(id);
        },output,output);
        Assert.Equal(1,opens);
        Assert.Equal(4,code);
        Assert.DoesNotContain("SECRET",output.ToString());
        Assert.Contains("Garmin Express",output.ToString());
        Assert.Contains("copyrighted",output.ToString());
    }

    [Theory]
    [InlineData("")]
    [InlineData("devices --export-fonts")]
    [InlineData("inspect --out")]
    [InlineData("inspect --out --no-hash")]
    [InlineData("inspect --max-probe -1")]
    [InlineData("inspect --max-probe 1.5")]
    [InlineData("inspect --unknown")]
    [InlineData("inspect --out A --out B")]
    [InlineData("inspect --export-fonts --export-fonts")]
    public void Usage(string raw) => Assert.Null(Cli.Parse(raw.Split(' '),DateTimeOffset.UnixEpoch));

    [Fact]
    public void HelpExplainsPartialInspection()
    {
        using var output = new StringWriter();
        int code = Cli.Run(["--help"],DateTimeOffset.UnixEpoch,() => throw new InvalidOperationException(),
            _ => throw new InvalidOperationException(),output,output);
        Assert.Equal(0,code);
        string help = output.ToString();
        Assert.Contains("6 partial",help);
        Assert.Contains("ExtData",help);
        Assert.Contains("declared font",help);
        Assert.Contains("empty font",help);
    }

    [Fact]
    public void DefaultsAndOptions()
    {
        var time = new DateTimeOffset(2026,12,26,12,34,56,TimeSpan.FromHours(4));
        var defaults = Cli.Parse(["inspect"],time)!;
        Assert.Equal(new InspectOptions(8192,true,false),defaults.Options);
        Assert.Equal(Path.Combine("work","inspect","20261226-083456"),defaults.Directory);
        var request = Cli.Parse(["inspect","--export-fonts","--max-probe","55","--no-hash","--out","dir"],time)!;
        Assert.Equal(new InspectOptions(55,false,true),request.Options);
        Assert.Equal("dir",request.Directory);
        Assert.Equal("--help",Cli.Parse(["--help"],time)!.Command);
        Assert.Equal("devices",Cli.Parse(["devices"],time)!.Command);
    }
}
