using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace GarminInspect.Core;

public sealed record FontResult(string? PartNumber, string? DeclaredFileName, string? DeclaredVersion,
    string? FoundFileName, bool Waiting, bool? Hidden, bool? ReadOnly, long? ReportedBytes)
{
    public string Status { get; init; } = "declared_not_visible";
    public string? Reason { get; init; }
    public long? BytesRead { get; init; }
    public string? Sha256 { get; init; }
    public FontMetadata? Metadata { get; init; }
}

public sealed class InspectionReport
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase, WriteIndented = true
    };

    public int SchemaVersion => 1;
    public string ToolVersion => typeof(InspectionReport).Assembly.GetName().Version!.ToString(3);
    public DateTimeOffset UtcTime { get; }
    public string AccessMode => "GENERIC_READ";
    public DeviceModel? Model { get; }
    public ExtDataInfo ExtData { get; }
    public long? FreeBytes { get; }
    public IReadOnlyList<FontResult> Fonts { get; }
    public IReadOnlyDictionary<string,int> Totals { get; }

    [JsonIgnore]
    public int ExitCode => Model == null || ExtData.FoundBy == "not_found" || Totals["declared_not_visible"] > 0 ||
        Totals["empty"] > 0 || Totals["visible_unreadable"] > 0 || Totals["size_mismatch"] > 0 ? 6 : 0;

    private readonly string declaredSummary;

    internal InspectionReport(DateTimeOffset now, DeviceModel? model, ExtDataInfo info,
        IEnumerable<FontResult> fonts, int declaredRead, long? freeBytes)
    {
        FreeBytes = freeBytes;
        UtcTime = now.ToUniversalTime();
        Model = model;
        declaredSummary = model == null ? "Declared font count unknown because the manifest is unavailable." :
            $"Read {declaredRead} of {model.UpdateFiles.Distinct().Count()} declared fonts.";
        ExtData = info;
        Fonts = fonts.OrderBy(f => f.PartNumber,StringComparer.Ordinal)
            .ThenBy(f => f.FoundFileName,StringComparer.Ordinal).ThenBy(f => f.DeclaredFileName,StringComparer.Ordinal).ToArray();
        string[] statuses = ["read","empty","declared_not_visible","visible_unreadable","size_mismatch","not_hashed"];
        Totals = statuses.ToDictionary(s => s, s => Fonts.Count(f => f.Status == s));
    }

    public string Json() => JsonSerializer.Serialize(this,Options) + "\n";

    public string Summary() => $"{declaredSummary} ExtData {ExtData.FoundBy}, {ExtData.Probed} handles probed, last answer at {ExtData.LastAnswered}" +
        (ExtData.CapHit ? " (limit reached)" : "") + ". " +
        string.Join(", ",Totals.Select(t => $"{t.Value} {t.Key}")) + "." +
        (Fonts.Any(f => f.Reason == Cli.Busy) ? " " + Cli.Busy : "");

    public string Markdown()
    {
        var text = new StringBuilder();
        text.AppendLine("# Garmin font inspection").AppendLine();
        text.AppendLine($"garmin-inspect {ToolVersion} · {UtcTime:O} · {AccessMode}").AppendLine();
        if (Model != null)
        {
            string description = System.Net.WebUtility.HtmlEncode(Model.Description ?? "Unknown")
                .Replace("[","&#91;").Replace("]","&#93;").Replace("!","&#33;");
            text.AppendLine($"Model {description} ({Model.PartNumber ?? "unknown"}), software {Model.SoftwareVersion ?? "unknown"}.");
        }
        else text.AppendLine("Device manifest unavailable.");
        text.AppendLine().AppendLine(Summary()).AppendLine();
        text.AppendLine(FreeBytes is { } free ? $"Free space {free} bytes." : "Free space unknown.").AppendLine();
        text.AppendLine($"Vendor listing {ExtData.VendorListing}. Hidden objects: {ExtData.VendorFiles} listed by the watch, " +
            $"{ExtData.WithoutDetails} without details, {ExtData.InOtherFolders} in other folders, {ExtData.Folders} folders, {ExtData.UnrecognizedFiles} unrecognized files in ExtData.").AppendLine();
        foreach (var (note,count) in ExtData.LookupNotes)
            text.AppendLine($"Lookup: {count} × {note}.").AppendLine();
        text.AppendLine("| Part | Declared | Version | Found | Visibility | Read only | Status | Reported bytes | Bytes read |")
            .AppendLine("|---|---|---|---|---|---|---|---:|---:|");
        foreach (var f in Fonts)
        {
            string visibility = f.Hidden switch { true => "hidden", false => "listed", null => "—" };
            text.AppendLine($"| {f.PartNumber ?? "—"} | {f.DeclaredFileName ?? "—"} | {f.DeclaredVersion ?? "—"} | " +
                $"{f.FoundFileName ?? "—"}{(f.Waiting ? " (waiting)" : "")} | {visibility} | {f.ReadOnly?.ToString() ?? "unknown"} | " +
                $"{f.Status} | {f.ReportedBytes} | {f.BytesRead} |");
        }
        foreach (var f in Fonts.Where(f => f.FoundFileName != null))
        {
            text.AppendLine().AppendLine($"## {f.FoundFileName}").AppendLine();
            if (f.Reason != null) text.AppendLine(f.Reason).AppendLine();
            if (f.Metadata is { } m)
            {
                if (m.Malformed != null) text.AppendLine($"Malformed font. {m.Malformed}").AppendLine();
                if (m.Flags != null)
                    text.AppendLine($"{m.PixelFormat} ({m.Flags}), height {m.Height}, baseline {m.Baseline}, {m.GlyphCount} glyphs, {m.RangeCount} ranges.");
                if (m.Xor76 != null) text.AppendLine($"XOR 0x76 {m.Xor76}, trailer {m.Trailer}.");
                if (m.PartNumber != null) text.AppendLine($"Embedded part {m.PartNumber}, version {m.Version}.");
                if (m.Coverage is { } c)
                    text.AppendLine().AppendLine($"Coverage ({m.CoverageBasis}) · Mkhedruli {c.Mkhedruli}/33, Mtavruli {c.Mtavruli}/33, Georgian block {c.GeorgianAll}/96, " +
                        $"Armenian {c.Armenian}/95, Basic Latin {c.BasicLatin}/95, Cyrillic {c.Cyrillic}/256.");
            }
            if (f.Sha256 != null) text.AppendLine().AppendLine($"SHA-256 {f.Sha256}");
        }
        return text.ToString();
    }
}
