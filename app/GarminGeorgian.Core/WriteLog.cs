using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using GarminStage.Core;

namespace GarminGeorgian.Core;

// One line per event. The next start of the app reads it to recognise a copy that never ended.
public sealed class WriteLog(string path, IReadOnlyList<string> parts)
{
    private sealed record Entry(DateTimeOffset Utc, string? Event, StageStep? Step, string? Part, string? Sha256 = null,
        StageOutcome? Outcome = null, StageReach? Reach = null);
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping, Converters = { new JsonStringEnumConverter() }
    };

    // On disk before it returns, or it throws, and then nothing may be sent.
    public void Starting(DateTimeOffset utc, StageStep step, string part, string? sha256) => Append(new(utc,"start",step,part,sha256));

    public void Finished(DateTimeOffset utc, StageStep step, string part, StageOutcome outcome, StageReach reach) =>
        TryAppend(new(utc,"end",step,part,null,outcome,reach));

    // A broken file on the watch, whoever made it. The next start of the app must not forget it.
    public void Broken(DateTimeOffset utc, string part) => TryAppend(new(utc,"broken",null,part));

    public void Cleared(DateTimeOffset utc, string part) => TryAppend(new(utc,"cleared",null,part));

    // An end that cannot be written leaves the part open. That is the careful side.
    private void TryAppend(Entry entry)
    {
        try { Append(entry); }
        catch (Exception e) when (AppPaths.IsFileError(e)) { }
    }

    private void Append(Entry entry)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var file = new FileStream(path,FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.Read);
        string line = JsonSerializer.Serialize(entry with { Utc = entry.Utc.ToUniversalTime() },Json) + "\n";
        if (file.Length > 0)
        {
            // Half a line from a crash must not swallow this one.
            file.Seek(-1,SeekOrigin.End);
            if (file.ReadByte() != '\n') line = "\n" + line;
        }
        file.Write(Encoding.UTF8.GetBytes(line));
        file.Flush(true);
    }

    // Until a copy was seen whole on the watch, or gone, it may be broken. Interrupted: this PC certainly started one. Open: that, a broken
    // file that was seen, and every font while the log cannot be trusted. Doubt is a reason to warn, never a proof that a file on the watch is ours.
    public (IReadOnlySet<string> Interrupted, IReadOnlySet<string> Open) Read()
    {
        HashSet<string> interrupted = [], doubtful = [];
        string[] lines = [];
        try { lines = File.ReadAllLines(path); }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { }
        catch (Exception e) when (AppPaths.IsFileError(e)) { doubtful.UnionWith(parts); }
        foreach (string line in lines)
        {
            Entry? entry = null;
            try { entry = JsonSerializer.Deserialize<Entry>(line,Json); }
            catch (JsonException) { }
            string part = entry?.Part is { } known && parts.Contains(known) ? known : "";
            switch (part.Length > 0 ? entry : null)
            {
                // A removal cannot create half a file, and one that did not happen changes nothing.
                case { Event: "start", Step: StageStep.Discard }:
                case { Event: "end", Outcome: StageOutcome.NotDeleted, Step: StageStep.Discard }: break;
                case { Event: "start", Step: not null }:
                case { Event: "end", Outcome: StageOutcome.Unverified or StageOutcome.StagedVerified }: interrupted.Add(part); break;
                case { Event: "broken" }: doubtful.Add(part); break;
                case { Event: "end", Outcome: not null }:
                case { Event: "cleared" }:
                    interrupted.Remove(part);
                    doubtful.Remove(part);
                    break;
                default: doubtful.UnionWith(parts); break;
            }
        }
        return (interrupted,interrupted.Union(doubtful).ToHashSet());
    }

    public IReadOnlySet<string> Unfinished() => Read().Open;
}
