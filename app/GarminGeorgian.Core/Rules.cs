using GarminStage.Core;

namespace GarminGeorgian.Core;

public sealed record AppState(WatchReading? Reading, IReadOnlyList<BackupInfo> Backups, IReadOnlySet<string> OriginalsOnDisk, IReadOnlySet<string> Unfinished);
public enum AppAction { Read, BackUp, Write, Restore, RemoveWaiting }
public sealed record Availability(bool Enabled, TextId? Reason);

public static class Rules
{
    // 1 if the watch turns out not to load several fonts in one restart.
    public const int FontsPerRestart = 3;
    private const long Reserve = 16 * 1024 * 1024;

    public static Availability For(AppAction action, AppState state, int fontsPerRestart = FontsPerRestart)
    {
        var reason = action switch
        {
            AppAction.Read => null,
            AppAction.BackUp => state.Reading == null ? TextId.ReadFirst : state.Reading.FontCount == 0 ? TextId.NoFonts : null,
            AppAction.RemoveWaiting => Removal(state),
            _ => Copy(action,state,fontsPerRestart)
        };
        return new(reason == null,reason);
    }

    private static TextId? Removal(AppState state)
    {
        if (state.Reading is not { } reading) return TextId.ReadFirst;
        if (!reading.RightModel) return TextId.OtherModel;
        if (!reading.Fonts.Any(f => f.WaitingIsOurs || f.Broken)) return TextId.NothingToRemove;
        var next = Next(AppAction.RemoveWaiting,reading);
        if (next.Count == 0) return reading.Fonts.Any(f => f.Waiting == WaitingState.Unconfirmed) ? TextId.KeepChargingAndAsk : TextId.Protected;
        // A waiting original can be the only one left. A backup saves it from the loaded font, or else loading it is the way back.
        var only = reading.Fonts.Where(f => next.Contains(f.Target) && f.Waiting == WaitingState.Original && !state.OriginalsOnDisk.Contains(f.Target.Part)).ToArray();
        return only.Length == 0 ? null : only.Any(f => f.State == FontState.Unknown) ? TextId.RestartToLoad : TextId.BackUpFirst;
    }

    private static TextId? Copy(AppAction action, AppState state, int fontsPerRestart)
    {
        if (state.Reading is not { } reading) return TextId.ReadFirst;
        if (!reading.RightModel) return TextId.OtherModel;
        if (reading.Fonts.Any(f => f.Waiting == WaitingState.Incomplete)) return TextId.RemoveFirst;
        if (reading.Fonts.Any(f => f.Waiting == WaitingState.Unconfirmed)) return TextId.KeepChargingAndAsk;
        if (reading.ForeignWaiting) return TextId.RestartFirst;
        if (reading.Fonts.Any(f => f.Waiting != WaitingState.None)) return TextId.RestartToLoad;
        if (reading.Fonts.Count == 0 || reading.Fonts.Any(f => f.State == FontState.Unknown)) return TextId.UnknownFont;
        var next = Next(action,reading,fontsPerRestart);
        if (next.Count == 0) return action == AppAction.Write ? TextId.AllGeorgian : TextId.AllOriginal;
        // Writing needs the way back for all three. Restoring needs what it writes.
        var needed = action == AppAction.Write ? reading.Fonts : reading.Fonts.Where(f => f.State == FontState.Georgian);
        if (needed.Any(f => !state.OriginalsOnDisk.Contains(f.Target.Part))) return TextId.BackUpFirst;
        long size = next.Sum(t => action == AppAction.Write ? t.BuildBytes : t.OriginalBytes);
        return reading.FreeBytes is { } free && free >= size + Reserve ? null : TextId.NoSpace;
    }

    // What the action would do now, in the approved order. While one copy is broken, only that one may go: the whole ones can still be loaded.
    public static IReadOnlyList<StageTarget> Next(AppAction action, WatchReading reading, int fontsPerRestart = FontsPerRestart) => action switch
    {
        AppAction.Write => reading.Fonts.Where(f => f.State == FontState.Original).Take(fontsPerRestart).Select(f => f.Target).ToArray(),
        AppAction.Restore => reading.Fonts.Where(f => f.State == FontState.Georgian).Take(fontsPerRestart).Select(f => f.Target).ToArray(),
        AppAction.RemoveWaiting => reading.Fonts.Where(f => f.WaitingRemovable &&
            (f.Broken || !reading.Fonts.Any(o => o.Broken))).Select(f => f.Target).ToArray(),
        _ => []
    };
}
