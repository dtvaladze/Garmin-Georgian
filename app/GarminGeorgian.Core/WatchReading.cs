using System.Security.Cryptography;
using GarminStage.Core;

namespace GarminGeorgian.Core;

public enum FontState { Original, Georgian, Unknown }
public enum WaitingState { None, Original, Georgian, Incomplete, Unconfirmed, Foreign }

public sealed record FontStatus(StageTarget Target, FontState State, WaitingState Waiting, bool WaitingRemovable,
    IReadOnlyList<ReadOnlyMemory<byte>> KnownFiles)
{
    // A restart could load half a font.
    public bool Broken => Waiting is WaitingState.Incomplete or WaitingState.Unconfirmed;
    public bool WaitingIsOurs => Waiting is WaitingState.Original or WaitingState.Georgian or WaitingState.Incomplete;
}

public sealed record WatchReading(string? ModelName, string? Software, bool RightModel, bool KnownSoftware, int FontCount, long? FreeBytes,
    IReadOnlyList<FontStatus> Fonts, bool ForeignWaiting)
{
    // interrupted: this PC started a copy that was never seen whole. doubtful: something may be broken, for any reason.
    public static WatchReading From(StageSurvey survey, IReadOnlySet<string> interrupted, IReadOnlySet<string> doubtful)
    {
        var fonts = survey.Parts.Select(p => Status(p,interrupted.Contains(p.Target.Part),doubtful.Contains(p.Target.Part))).ToArray();
        return new(survey.ModelName,survey.Software,survey.RightModel,survey.Parts.Count > 0 && survey.Parts.All(p => p.Target.Software == survey.Software),
            survey.FontCount,survey.FreeBytes,fonts,survey.OtherWaiting > 0 || fonts.Any(f => f.Waiting == WaitingState.Foreign));
    }

    private static FontStatus Status(SurveyPart part, bool interrupted, bool doubtful)
    {
        var target = part.Target;
        byte[]? content = part.Imported is [var loaded] && loaded.Name == target.Part + ".fnt" ? loaded.Content : null;
        string? hash = content == null ? null : Convert.ToHexStringLower(SHA256.HashData(content));
        var state = hash == target.OriginalSha256 ? FontState.Original : hash == target.BuildSha256 ? FontState.Georgian : FontState.Unknown;
        var known = Known(target,state,content);
        var waiting = part.Waiting switch
        {
            [] => WaitingState.None,
            [var file] => WaitingRules.Classify(target,file.Name,file.Content,known,interrupted,file.Size) switch
            {
                WaitingKind.Original => WaitingState.Original,
                WaitingKind.Georgian => WaitingState.Georgian,
                WaitingKind.Incomplete => WaitingState.Incomplete,
                WaitingKind.Unconfirmed => WaitingState.Unconfirmed,
                _ => WaitingState.Foreign
            },
            _ => WaitingState.Foreign
        };
        // A loaded font that cannot be read leaves nothing to compare with.
        if (waiting == WaitingState.Foreign && (interrupted || doubtful || content == null)) waiting = WaitingState.Unconfirmed;
        return new(target,state,waiting,part.Waiting is [{ ReadOnly: false }] && waiting is not (WaitingState.Unconfirmed or WaitingState.Foreign),known);
    }

    // The loaded font gives both files, so half a copy can be recognised without a backup.
    private static IReadOnlyList<ReadOnlyMemory<byte>> Known(StageTarget target, FontState state, byte[]? content)
    {
        if (state == FontState.Unknown) return [];
        try { return [content,state == FontState.Original ? FontBuilder.Build(target,content!) : FontBuilder.Recover(target,content!)]; }
        catch (BitmapFontException) { return [content]; }
    }
}
