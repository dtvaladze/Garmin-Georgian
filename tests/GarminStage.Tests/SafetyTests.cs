using System.Text.RegularExpressions;

namespace GarminStage.Tests;

// The writing program is small enough to pin down in its source: one way to create, one way to delete.
public class SafetyTests
{
    private static string Root()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName,"GarminGeorgian.slnx"))) return dir.FullName;
        throw new InvalidOperationException("Cannot locate solution");
    }

    private static string Source(string project) => string.Join("\n",Directory
        .GetFiles(Path.Combine(Root(),"stage",project),"*.cs").Select(File.ReadAllText));

    [Fact]
    public void OneCreateOneDeleteAndNoOtherWayToWrite()
    {
        string app = Source("GarminStage");
        Assert.Single(Regex.Matches(app,@"\.CreateObjectWithPropertiesAndData\("));
        Assert.Single(Regex.Matches(app,@"\bcontent\.Delete\("));
        Assert.Single(Regex.Matches(app,@"\.Commit\("));
        Assert.Single(Regex.Matches(app,@"\.Open\(id,client\)"));
        Assert.Contains("PORTABLE_DEVICE_DELETE_NO_RECURSION",app);
        foreach (string word in (string[])["CreateObjectWithPropertiesOnly","SetValues","CreateResource","WITH_RECURSION",
            "SendCommand","MTP_EXT",".Move(",".Copy(","UpdateObjectWithPropertiesAndData","Process."])
            Assert.DoesNotContain(word,app + File.ReadAllText(Path.Combine(Root(),"stage","GarminStage","NativeMethods.txt")));
    }

    [Fact]
    public void OnlyAnApprovedRecordCanOpenEitherConnection()
    {
        string app = Source("GarminStage");
        Assert.Contains("(id,target) => new WpdStagingWatch(id,target)",app);
        Assert.Contains("private readonly StageTarget target;",app);
        Assert.Single(Regex.Matches(app,@"\bStageTarget\.Approved\b"));
        Assert.Single(Regex.Matches(app,@"\.OpenReader\("));
        Assert.Matches(@"internal WpdStagingWatch\(string id, StageTarget target\)\s*\{\s*" +
            @"if \(!StageTarget\.Approved\.Contains\(target\) \|\| !Mtp\.IsGarmin\(id\)\) throw new InvalidOperationException\(\);\s*" +
            @"this\.target = target;\s*reader = ReadOnlyWatch\.OpenReader\(id\);[^}]*opening\.Open\(id,client\);",app);
    }

    [Fact]
    public void ContentIsCheckedBeforeAnythingIsCreated()
    {
        string app = Source("GarminStage");
        Assert.Matches(@"void RequireApproved\(string name, ReadOnlySpan<byte> data\)\s*\{\s*" +
            @"string hash = Convert\.ToHexStringLower\(SHA256\.HashData\(data\)\);\s*" +
            @"if \(used \|\| name != target\.Part \+ ""\.tmp"" \|\|\s*" +
            @"!\(hash == target\.BuildSha256 && data\.Length == target\.BuildBytes \|\|\s*" +
            @"hash == target\.OriginalSha256 && data\.Length == target\.OriginalBytes\)\)\s*" +
            @"throw new InvalidOperationException\(\);\s*used = true;\s*\}",app);
        Assert.Matches(@"uint Create\([^)]*\)\s*\{\s*RequireApproved\(name,data\.Span\);[\s\S]*?" +
            @"values\.SetStringValue\(WPD_OBJECT_NAME,name\);\s*" +
            @"values\.SetStringValue\(WPD_OBJECT_ORIGINAL_FILE_NAME,name\);[^}]*" +
            @"content\.CreateObjectWithPropertiesAndData\(values,[^}]*fixed \(byte\* start = data\.Span\)",app);
        Assert.Matches(@"stream\.Revert\(\)",app);
    }

    [Fact]
    public void OnlyTheChosenWaitingNameCanBeDeleted()
    {
        Assert.Matches(@"void Delete\([^)]*\)\s*\{\s*if \(used \|\| file\.IsFolder \|\| file\.Name != target\.Part \+ ""\.tmp""\) " +
            @"throw new InvalidOperationException\(\);\s*used = true;[^}]*\{file\.Handle:X\}[\s\S]*?content\.Delete\(",
            Source("GarminStage"));
    }

    // Windows object IDs that cannot be read are dropped by the inspector. Here one could hide a waiting file.
    [Fact]
    public void AnUnreadableObjectIdStopsTheWritingSession()
    {
        Assert.Matches(@"IReadOnlyList<uint> Children\(uint storage, uint parent\)\s*\{\s*var children = reader\.Children\(storage,parent\);\s*" +
            @"if \(reader\.UnreadableIds != 0\) throw new DeviceDataException",Source("GarminStage"));
        string inspector = File.ReadAllText(Path.Combine(Root(),"src","GarminInspect","WpdSource.cs"));
        Assert.Matches(@"else if \(prefix == 'o'\) UnreadableIds\+\+;",inspector);
    }

    [Fact]
    public void LogicCallsCreateAndDeleteFromOnePlaceEach()
    {
        string core = Source("GarminStage.Core");
        Assert.Single(Regex.Matches(core,@"\bwatch\.Create\("));
        Assert.Single(Regex.Matches(core,@"\bwatch\.Delete\("));
    }

    [Fact]
    public void OnlyTheFactoryAndProgramOpenTheWritingConnection()
    {
        string directory = Path.Combine(Root(),"stage","GarminStage");
        foreach (string name in new[] { "StagingWatch.cs","Program.cs" })
        {
            string file = File.ReadAllText(Path.Combine(directory,name));
            Assert.Single(Regex.Matches(file,@"\bnew WpdStagingWatch\(id,target\)"));
        }
        string stage = Source("GarminStage") + Source("GarminStage.Core");
        Assert.Equal(2,Regex.Matches(stage,@"\bnew\s+(?:[\w.:]+\.)?WpdStagingWatch\s*\(").Count);
        Assert.DoesNotMatch(@"\bStagingWatch\s*\.\s*Open\s*\(",stage);
    }
}
