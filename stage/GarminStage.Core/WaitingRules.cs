using System.Security.Cryptography;
using GarminInspect.Core;

namespace GarminStage.Core;

// Incomplete: provably the beginning of one of our files, or empty after our own copy broke off. Only this and whole files may be removed.
// Unconfirmed: broken or never finished, but nothing proves whose it is. Not to be removed, and no reason to restart.
public enum WaitingKind { Original, Georgian, Incomplete, Unconfirmed, Foreign }

public static class WaitingRules
{
    // Longer than the header and tables that fonts can share.
    private const int Telling = 64 * 1024;

    private static WaitingKind? Complete(StageTarget target, ReadOnlySpan<byte> bytes)
    {
        if (bytes.IsEmpty || bytes.Length > FontStream.Limit ||
            bytes.Length != target.OriginalBytes && bytes.Length != target.BuildBytes) return null;
        string hash = Convert.ToHexStringLower(SHA256.HashData(bytes));
        if (bytes.Length == target.OriginalBytes && hash == target.OriginalSha256) return WaitingKind.Original;
        if (bytes.Length == target.BuildBytes && hash == target.BuildSha256) return WaitingKind.Georgian;
        return null;
    }

    internal static void RequireKnown(StageTarget target, ReadOnlySpan<byte> bytes)
    {
        if (Complete(target,bytes) == null)
            throw new ArgumentException("Reference file size or SHA-256 does not match.");
    }

    public static bool MayRemove(WaitingKind kind) => kind is WaitingKind.Original or WaitingKind.Georgian or WaitingKind.Incomplete;

    // size: what the listing or the watch says. A broken copy can still have the size that was announced for the whole file.
    // Its first bytes prove little then, so our own log must also know of an unfinished copy, or the beginning must be long.
    public static WaitingKind Classify(StageTarget target, string name, byte[]? content,
        IReadOnlyList<ReadOnlyMemory<byte>> known, bool interrupted, long? size)
    {
        foreach (var file in known) RequireKnown(target,file.Span);
        if (name != target.WaitingName) return WaitingKind.Foreign;
        if (content != null)
        {
            bool exact = size == null || size == content.Length;
            if (exact && Complete(target,content) is { } complete) return complete;
            if (content.Length > 0 && known.Any(f => content.Length < f.Length && (exact || size == f.Length && (interrupted || content.Length >= Telling)) && f.Span.StartsWith(content)))
                return WaitingKind.Incomplete;
            if (content.Length == 0 && interrupted && (exact || size == target.OriginalBytes || size == target.BuildBytes))
                return WaitingKind.Incomplete;
            if (content.Length == 0 || !exact) return WaitingKind.Unconfirmed;
        }
        return interrupted || content == null ? WaitingKind.Unconfirmed : WaitingKind.Foreign;
    }
}
