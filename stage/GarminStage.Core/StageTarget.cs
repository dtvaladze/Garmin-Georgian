using System.Collections.Immutable;
using GarminInspect.Core;

namespace GarminStage.Core;

public interface IStagingWatch : IReadOnlyMtpSource
{
    uint Create(uint storage, uint parent, string name, ReadOnlyMemory<byte> data);
    void Delete(MtpObject file);
    // The watch's own answer, never what Windows remembers. Null only if the watch says there is no such object.
    MtpObject? AskWatch(uint handle);
}

public sealed record StageTarget(string ModelPart, string Software, string Part,
    string OriginalSha256, long OriginalBytes, string BuildSha256, long BuildBytes)
{
    public static IReadOnlyList<StageTarget> Approved { get; } = ImmutableList.Create<StageTarget>(
        new("006-B4587-00","16.12","006-D8945-50",
            "afcfb4285c04e55a33a8f778121e977e4baddee3e96d1138ff76b6e5dbb19963",2632608,
            "cf041a8ac4f950cd30481773110c37cf7c029b31aa360082cfc4fd78b29655d0",2644134),
        new("006-B4587-00","16.12","006-D8945-64",
            "76f6669f1fd6ef1088793526914c28060b3b06fb4d05b7243f1abbe0dfe21b89",4011909,
            "2b015026a85dff409717058cc094f9d7f6d5fe3c8360ec9c266349a67fa0f435",4028641),
        new("006-B4587-00","16.12","006-D8945-13",
            "9e352b5e6643809bc46470b2b5b8d2b581145b5739cc3ddaab4f1c646c3e6763",3652189,
            "a32fc42bd27b299b33afd95ee8846156d6374219b23db2c0095c9143805f1b83",3668477),
        new("006-B4587-00","16.12","006-D8945-46",
            "f245b54ddab8d3168497657dd365c8b6252b0d14afc29770f58a399a18c3e5af",5288565,
            "0342d956af12786cb98e372103df1af2882b4d95ee28cc2ee322a12703d71418",5312013));

    internal string WaitingName => Part + ".tmp";
    internal long Size(StageStep step) => step == StageStep.Install ? BuildBytes : OriginalBytes;
    internal string Hash(StageStep step) => step == StageStep.Install ? BuildSha256 : OriginalSha256;
}

public enum StageStep { Install, Restore, Discard }
public enum StageOutcome { NotWritten, StagedVerified, Unverified, NotDeleted, Discarded }
public record StageCheck(bool Passed, string Message);
public record StageResult(StageOutcome Outcome, string Message);
