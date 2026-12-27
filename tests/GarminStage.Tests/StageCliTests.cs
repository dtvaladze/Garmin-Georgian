using GarminInspect.Core;
using GarminStage.Core;
using static GarminStage.Tests.FakeWatch;

namespace GarminStage.Tests;

public class StageCliTests
{
    private const string Device = @"\\?\usb#vid_091e&pid_4e77#SERIALSECRET";
    private const string Other = @"\\?\usb#vid_0001&pid_0002#OTHERSECRET";
    private const string Path = "local SECRET file";
    private static readonly string Install = $"install-{Part}-{Target.BuildSha256[..12]}";
    private static readonly string Restore = $"restore-{Part}-{Target.OriginalSha256[..12]}";
    private const string Discard = "discard-" + Part;
    private readonly FakeWatch watch = new();
    private byte[] local = Build;
    private Exception? fileError;
    private int lists, files;
    private Func<IReadOnlyList<string>> devices = () => [Other,Device];
    private string? openedPath;
    private StageTarget? writerTarget;

    private string Run(int expected, params string[] args)
    {
        using var output = new StringWriter();
        int code = StageCli.Run(args,() =>
        {
            lists++;
            return devices();
        },id => id == Device ? watch.OpenRead() : throw new IOException(id),
          (id,target) =>
          {
              writerTarget = target;
              return id == Device ? watch.OpenWrite() : throw new IOException(id);
          },output,output,Targets,path =>
          {
              files++;
              openedPath = path;
              if (fileError != null) throw fileError;
              return new MemoryStream(local);
          });
        string text = output.ToString();
        Assert.Equal(expected,code);
        Assert.InRange(watch.Creates,0,1);
        Assert.InRange(watch.Deletes,0,1);
        Assert.NotEmpty(text);
        Assert.DoesNotContain("SECRET",text);
        Assert.DoesNotContain("vid_",text);
        Assert.DoesNotContain("4e77",text,StringComparison.OrdinalIgnoreCase);
        return text;
    }

    [Fact]
    public void UsageListsAllApprovedPartsByDefault()
    {
        using var output = new StringWriter();
        int code = StageCli.Run([],() => throw new InvalidOperationException(),
            _ => throw new InvalidOperationException(),(_,_) => throw new InvalidOperationException(),output,output);
        Assert.Equal(1,code);
        Assert.Contains("PART must be 006-D8945-50 or 006-D8945-13 or 006-D8945-46.",output.ToString());
        Assert.DoesNotContain("006-D8945-64",output.ToString());
    }

    [Fact]
    public void RemovedPartIsAUsageErrorBeforeAnyIO()
    {
        using var output = new StringWriter();
        int code = StageCli.Run(["install","--part","006-D8945-64","--file",Path],
            () => throw new InvalidOperationException(),_ => throw new InvalidOperationException(),
            (_,_) => throw new InvalidOperationException(),output,output,openFile:_ => throw new IOException(Path));
        Assert.Equal(1,code);
        Assert.DoesNotContain("006-D8945-64",output.ToString());
        Assert.DoesNotContain("SECRET",output.ToString());
    }

    [Fact]
    public void OtherSoftwareIsRefusedEvenWithApproval()
    {
        watch.Manifest(software:"1705");
        Assert.DoesNotContain("--approve",Run(2,"install","--part",Part,"--file",Path));
        Assert.Contains("software",Run(2,"install","--part",Part,"--file",Path,"--approve",Install),
            StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("write",watch.Sessions);
        Assert.Equal(0,watch.Creates);
    }

    [Fact]
    public void DryRunReportsAllChecksAndTheSpecificApproval()
    {
        string report = Run(0,"install","--part",Part,"--file",Path);
        foreach (string word in new[] { "local","size","SHA-256","build","model","software","GARMIN/ExtData",
            "imported","original","waiting","free","16 MiB","would",Name,"--approve " + Install })
            Assert.Contains(word,report,StringComparison.OrdinalIgnoreCase);
        Assert.Equal(Path,openedPath);
        Assert.Equal(1,files);
        Assert.Equal(["read","close read"],watch.Sessions);
        Assert.Equal(0,watch.Creates);
        Assert.Equal(0,watch.Deletes);
    }

    [Fact]
    public void ApprovedInstallOpensTheLocalFileOnce()
    {
        string message = Run(0,"install","--part",Part,"--file",Path,"--approve",Install);
        Assert.Contains("verified",message,StringComparison.OrdinalIgnoreCase);
        Assert.Same(Target,writerTarget);
        Assert.Equal(1,files);
        Assert.Equal(["read","close read","write","close write"],watch.Sessions);
        Assert.Equal(1,watch.Creates);
        Assert.Equal(Build,watch.Data[Waiting]);
    }

    [Fact]
    public void RestoreCodeUsesTheOriginal()
    {
        local = Original;
        watch.Put(Imported,Part + ".fnt",Build,true);
        string report = Run(0,"restore","--part",Part,"--file",Path);
        Assert.Contains("--approve " + Restore,report);
        Assert.Contains("original",report,StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("write",watch.Sessions);
        Assert.Contains("verified",Run(0,"restore","--approve",Restore,"--file",Path,"--part",Part),
            StringComparison.OrdinalIgnoreCase);
        Assert.Equal(1,watch.Creates);
        Assert.Equal(Original,watch.Data[Waiting]);
    }

    [Fact]
    public void RestoreOverrideMustReachBothSessions()
    {
        local = Original;
        watch.Put(Imported,Part + ".fnt",[67],true);
        Run(0,"restore","--part",Part,"--file",Path,"--allow-unexpected","--approve",Restore);
        Assert.Equal(1,watch.Creates);
    }

    [Fact]
    public void DiscardDoesNotNeedALocalFile()
    {
        watch.Put(Waiting,Name,Build);
        string text = Run(0,"discard","--part",Part);
        Assert.Contains("--approve " + Discard,text);
        Assert.Contains("delete",text,StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0,watch.Deletes);
        Assert.DoesNotContain("write",watch.Sessions);
        Run(0,"discard","--part",Part,"--approve",Discard);
        Assert.Equal(1,watch.Deletes);
        Assert.Equal(0,files);
    }

    [Theory]
    [InlineData("other part")]
    [InlineData("wrong hash")]
    [InlineData("short")]
    [InlineData("trailing byte")]
    [InlineData("unreadable")]
    public void DiscardFileMustBeApproved(string fault)
    {
        watch.Put(Waiting,Name,Build);
        switch (fault)
        {
            case "other part": local = SecondBuild; break;
            case "wrong hash": local = new byte[Original.Length]; break;
            case "short": local = Build[..^1]; break;
            case "trailing byte": local = [.. Original,0]; break;
            case "unreadable": fileError = new UnauthorizedAccessException(Path); break;
        }
        Assert.Contains("SHA-256",Run(2,"discard","--part",Part,"--file",Path,"--approve",Discard));
        Assert.Equal(1,files);
        Assert.Equal(0,lists);
        Assert.Empty(watch.Sessions);
        Assert.Equal(0,watch.Deletes);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void DiscardChecksThePrefixAgainstTheSuppliedFile(bool original)
    {
        byte[] known = original ? Original : Build;
        watch.Put(Waiting,Name,known[..^1]);
        Assert.DoesNotContain("--approve",Run(2,"discard","--part",Part));
        local = original ? Build : Original;
        Run(2,"discard","--part",Part,"--file",Path,"--approve",Discard);
        local = known;
        string text = Run(0,"discard","--part",Part,"--file",Path);
        Assert.Contains("--approve " + Discard,text);
        Assert.Equal(2,files);
        Assert.DoesNotContain("write",watch.Sessions);
        Assert.Equal(0,watch.Deletes);
        Run(0,"discard","--part",Part,"--file",Path,"--approve",Discard);
        Assert.Equal(3,files);
        Assert.Equal(Path,openedPath);
        Assert.Equal(1,watch.Deletes);
        Assert.Equal(0,watch.Creates);
    }

    [Theory]
    [InlineData("install")]
    [InlineData("restore")]
    [InlineData("discard")]
    public void ExactlyOneApprovedPartBeforeAnyIO(string step)
    {
        string[] args = step == "discard" ? [step] : [step,"--file",Path];
        string usage = Run(1,args);
        Assert.Contains(step + " --part PART",usage);
        Assert.Contains(Part,usage);
        Assert.Contains(SecondPart,usage);
        Run(1,[.. args,"--part"]);
        Run(1,[.. args,"--part",Part,"--part",Part]);
        Run(1,[.. args,"--part",Part,"--part",SecondPart]);
        Run(1,[.. args,"--part","SECRET"]);
        Run(1,[.. args,"--part","006-D1234-03"]);
        Run(1,[.. args,"--part",Part.ToLowerInvariant()]);
        Run(1,[.. args,"--part",Part + " "]);
        Assert.Equal(0,files);
        Assert.Equal(0,lists);
        Assert.Empty(watch.Sessions);
    }

    [Theory]
    [InlineData("install")]
    [InlineData("restore")]
    [InlineData("discard")]
    public void SecondPartUsesItsOwnFileAndApproval(string step)
    {
        watch.Put(Imported,Part + ".fnt",Build,true);
        watch.Put(8,SecondPart + ".fnt",step == "restore" ? SecondBuild : SecondOriginal,true);
        string name = SecondPart + ".tmp";
        if (step == "discard") watch.Put(Waiting,name,SecondBuild);
        local = step == "install" ? SecondBuild : SecondOriginal;
        string[] args = [step,"--part",SecondPart];
        if (step != "discard") args = [.. args,"--file",Path];
        string code = step + "-" + SecondPart;
        if (step != "discard") code += "-" + Hash(local)[..12];

        string report = Run(0,args);
        Assert.Contains("GARMIN/ExtData/" + name,report);
        Assert.Contains("--approve " + code,report);
        Assert.Null(writerTarget);
        Run(0,[.. args,"--approve",code]);
        Assert.Same(SecondTarget,writerTarget);
        if (step == "discard") Assert.Equal(name,watch.Deleted?.Name);
        else
        {
            Assert.Equal(name,watch.Objects[Waiting].Name);
            Assert.Equal(local,watch.Data[Waiting]);
        }
        if (step == "discard") Assert.DoesNotContain(Imported,watch.Reads);
        else Assert.Contains(Imported,watch.Reads);
        Assert.Equal(Build,watch.Data[Imported]);
    }

    [Fact]
    public void CodeForAnotherPartIsRefusedBeforeAnyIO()
    {
        Run(1,"install","--part",SecondPart,"--file",Path,"--approve",Install);
        Run(1,"restore","--part",SecondPart,"--file",Path,"--approve",Restore);
        Run(1,"discard","--part",SecondPart,"--approve",Discard);
        Assert.Equal(0,files);
        Assert.Equal(0,lists);
        Assert.Empty(watch.Sessions);
    }

    [Theory]
    [InlineData("install")]
    [InlineData("restore")]
    public void FileForAnotherPartIsRefusedBeforeEnumeration(string step)
    {
        local = step == "install" ? Build : Original;
        Run(2,step,"--part",SecondPart,"--file",Path);
        local = step == "install" ? SecondBuild : SecondOriginal;
        Run(2,step,"--part",Part,"--file",Path);
        Assert.Equal(2,files);
        Assert.Equal(0,lists);
        Assert.Empty(watch.Sessions);
    }

    [Fact]
    public void WaitingFirstPartBlocksSecondPart()
    {
        local = SecondBuild;
        watch.Put(8,SecondPart + ".fnt",SecondOriginal,true);
        watch.Put(Waiting,Name,Build);
        string text = Run(2,"install","--part",SecondPart,"--file",Path);
        Assert.Contains("waiting file",text,StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("--approve",text);
        Assert.DoesNotContain(Waiting,watch.Reads);
        Assert.DoesNotContain("write",watch.Sessions);
    }

    [Theory]
    [InlineData("")]
    [InlineData("unknown")]
    [InlineData("install")]
    [InlineData("restore --file")]
    [InlineData("install --file --approve X")]
    [InlineData("install --file A --file B")]
    [InlineData("install --file A --allow-unexpected")]
    [InlineData("restore --allow-unexpected --file A --allow-unexpected")]
    [InlineData("discard --allow-unexpected")]
    [InlineData("discard --file")]
    [InlineData("discard --file A --file B")]
    [InlineData("discard --file A --approve X")]
    [InlineData("discard --interrupted")]
    [InlineData("discard --approve")]
    [InlineData("discard --approve X --approve Y")]
    [InlineData("discard --approve SECRET")]
    [InlineData("install --file A --approve X")]
    [InlineData("restore --file A --approve X")]
    [InlineData("install --file A --force")]
    public void RejectUsageAndWrongCodesBeforeEnumeration(string command)
    {
        var args = command.Split(' ',StringSplitOptions.RemoveEmptyEntries);
        Run(1,args.Length == 0 ? [] : [args[0],"--part",Part,.. args[1..]]);
        Assert.Empty(watch.Sessions);
        Assert.Equal(0,lists);
        Assert.Equal(0,files);
    }

    [Fact]
    public void ApprovalIsExactAndBoundToTheStep()
    {
        foreach (string code in new[] { Restore, Discard, Install[..^1], Install + "0", Install.ToUpperInvariant() })
            Run(1,"install","--part",Part,"--file",Path,"--approve",code);
        Assert.Equal(0,files);
        Assert.Equal(0,lists);
        Assert.Empty(watch.Sessions);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    public void ExactlyOneGarmin(int count)
    {
        devices = () => [Other,.. Enumerable.Repeat(Device,count)];
        Run(2,"install","--part",Part,"--file",Path,"--approve",Install);
        Assert.Empty(watch.Sessions);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AChangedSelectionCannotOpenTheWriter(bool another)
    {
        devices = () => lists == 1 ? [Device] : another ? [Device,Device + "2"] : [Device + "2"];
        Run(2,"install","--part",Part,"--file",Path,"--approve",Install);
        Assert.Equal(["read","close read"],watch.Sessions);
        Assert.Equal(0,watch.Creates);
    }

    [Theory]
    [InlineData("wrong hash")]
    [InlineData("short")]
    [InlineData("trailing byte")]
    [InlineData("unreadable")]
    public void WrongLocalFileNeverNeedsTheWatch(string fault)
    {
        switch (fault)
        {
            case "wrong hash": local = new byte[Build.Length]; break;
            case "short": local = Build[..^1]; break;
            case "trailing byte": local = [.. Build,0]; break;
            case "unreadable": fileError = new UnauthorizedAccessException(Path); break;
        }
        Run(2,"install","--part",Part,"--file",Path,"--approve",Install);
        Assert.Equal(0,lists);
        Assert.Empty(watch.Sessions);
    }

    [Fact]
    public void AnEnumerationExceptionDoesNotRevealTheDevicePath()
    {
        devices = () => throw new IOException(Device);
        Run(2,"install","--part",Part,"--file",Path,"--approve",Install);
        Assert.Empty(watch.Sessions);
    }

    [Fact]
    public void OverrideWarnsAboutMissingEvidenceBeforeOfferingApproval()
    {
        local = Original;
        watch.Objects.Remove(Imported);
        string text = Run(0,"restore","--part",Part,"--file",Path,"--allow-unexpected");
        Assert.Contains("unverified",text,StringComparison.OrdinalIgnoreCase);
        Assert.Contains("--approve " + Restore,text);
        Assert.DoesNotContain("write",watch.Sessions);
        Run(3,"restore","--part",Part,"--file",Path,"--allow-unexpected","--approve",Restore);
        Assert.Equal(1,watch.Creates);
    }

    [Fact]
    public void RefusedDryRunDoesNotOfferAnApproval()
    {
        watch.Free = null;
        Assert.DoesNotContain(Install,Run(2,"install","--part",Part,"--file",Path));
        Assert.Equal(["read","close read"],watch.Sessions);
    }

    [Fact]
    public void ExceptionsAndObjectDetailsArePrivate()
    {
        watch.ReadFailure = _ => new DeviceDataException(Device);
        Run(2,"install","--part",Part,"--file",Path,"--approve",Install);
        Assert.DoesNotContain("write",watch.Sessions);
        watch.ReadFailure = null;
        watch.Returned = 0x12345678;
        string text = Run(3,"install","--part",Part,"--file",Path,"--approve",Install);
        Assert.DoesNotContain("12345678",text);
        Assert.DoesNotContain("305419896",text);
        Assert.Contains("do not restart or unplug",text,StringComparison.OrdinalIgnoreCase);
        Assert.Equal(1,watch.Creates);
        Assert.Equal(0,watch.Deletes);
    }

    [Fact]
    public void ExceptionDuringDeleteIsAlsoUnverified()
    {
        watch.Put(Waiting,Name,Build);
        watch.OnDelete = () => throw new IOException(Device);
        string text = Run(3,"discard","--part",Part,"--approve",Discard);
        Assert.Contains("ask before the next step",text,StringComparison.OrdinalIgnoreCase);
        Assert.Equal(1,watch.Deletes);
    }
}
