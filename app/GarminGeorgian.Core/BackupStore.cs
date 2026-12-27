using System.Globalization;
using System.Runtime.ExceptionServices;
using System.Security.Cryptography;
using System.Text.Json;
using GarminInspect.Core;
using GarminStage.Core;

namespace GarminGeorgian.Core;

public sealed record BackupInfo(string Folder, DateTimeOffset Utc, int Fonts, bool Complete);

public sealed class BackupStore(AppPaths paths, IReadOnlyList<StageTarget> targets)
{
    private const string Partial = ".partial", Fonts = "fonts", Originals = "originals", Description = "backup.json";
    private const string Note = """
        ეს არის Garmin-ის შრიფტები თქვენი საათიდან. შეინახეთ ისინი მხოლოდ ამ კომპიუტერში და არავის გაუზიაროთ.

        These are Garmin's fonts from your watch. Keep them on this PC and do not share them.
        """;
    private sealed record Info(DateTimeOffset Utc, int Fonts, bool Complete, string? Model);
    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, WriteIndented = true };

    // Under a temporary name until everything is written, read again and compared.
    public BackupInfo Create(IReadOnlyMtpSource source, DateTimeOffset now)
    {
        Directory.CreateDirectory(paths.Backups);
        foreach (string stale in Directory.GetDirectories(paths.Backups,"*" + Partial)) TryDelete(stale);
        string name = now.ToString("yyyy-MM-dd HH-mm-ss",CultureInfo.InvariantCulture), folder = Path.Combine(paths.Backups,name);
        for (int i = 2; Path.Exists(folder); i++) folder = Path.Combine(paths.Backups,FormattableString.Invariant($"{name} ({i})"));
        string partial = folder + Partial;
        try
        {
            var watched = new WatchedSource(source,() => { },_ => { });
            var report = Inspector.Run(watched,now,new(ExportFonts: true),partial);
            if (watched.DiskError is { } error) ExceptionDispatchInfo.Throw(error);
            string[] files = Verify(Path.Combine(partial,Fonts));
            if (files.Length == 0) throw new DeviceDataException("No readable fonts.");
            foreach (var target in targets) Recover(target,partial);
            File.WriteAllText(Path.Combine(partial,"READ ME.txt"),Note);
            var info = new Info(now.ToUniversalTime(),files.Count(f => !IsWaiting(f)),report.ExitCode == 0,report.Model?.PartNumber);
            File.WriteAllText(Path.Combine(partial,Description),JsonSerializer.Serialize(info,Json));
            Rename(partial,folder);
            return new(folder,info.Utc,info.Fonts,info.Complete);
        }
        catch
        {
            TryDelete(partial);
            throw;
        }
    }

    private static string[] Verify(string folder)
    {
        var lines = File.ReadAllLines(Path.Combine(folder,"SHA256SUMS")).Select(l => l.Split("  ",2)).ToArray();
        foreach (var line in lines)
            if (Hash(File.ReadAllBytes(Path.Combine(folder,line[1]))) != line[0]) throw new IOException("A backup file differs from the watch.");
        return lines.Select(l => l[1]).ToArray();
    }

    private static void Recover(StageTarget target, string backup)
    {
        string path = Path.Combine(backup,Fonts,target.Part + ".fnt");
        if (!File.Exists(path) || new FileInfo(path).Length != target.BuildBytes) return;
        byte[] original;
        try { original = FontBuilder.Recover(target,File.ReadAllBytes(path)); }
        catch (BitmapFontException) { return; }   // Not our version. The original then counts as missing.
        Directory.CreateDirectory(Path.Combine(backup,Originals));
        string recovered = Path.Combine(backup,Originals,target.Part + ".fnt");
        File.WriteAllBytes(recovered,original);
        if (Hash(File.ReadAllBytes(recovered)) != target.OriginalSha256) throw new IOException("A recovered file differs.");
    }

    // Virus scanners open new files for a moment, and Windows then refuses to rename the folder.
    private static void Rename(string from, string to)
    {
        for (int attempt = 1; ; attempt++)
        {
            try { Directory.Move(from,to); return; }
            catch (Exception e) when (AppPaths.IsFileError(e) && attempt < 10) { Thread.Sleep(200); }
        }
    }

    private static void TryDelete(string folder)
    {
        try { if (Directory.Exists(folder)) Directory.Delete(folder,true); }
        catch (Exception e) when (AppPaths.IsFileError(e)) { }
    }

    private static bool IsWaiting(string name) => name.EndsWith(".tmp",StringComparison.OrdinalIgnoreCase);
    private static string Hash(byte[] data) => Convert.ToHexStringLower(SHA256.HashData(data));

    private string[] Folders()
    {
        try
        {
            return Directory.Exists(paths.Backups)
                ? Directory.GetDirectories(paths.Backups).Where(d => !d.EndsWith(Partial,StringComparison.OrdinalIgnoreCase)).OrderDescending(StringComparer.Ordinal).ToArray()
                : [];
        }
        catch (Exception e) when (AppPaths.IsFileError(e)) { return []; }
    }

    private static Info? Describe(string folder)
    {
        try { return JsonSerializer.Deserialize<Info>(File.ReadAllText(Path.Combine(folder,Description)),Json); }
        catch (Exception e) when (AppPaths.IsFileError(e) || e is JsonException) { return null; }
    }

    // Every file is there, and the three that matter still have their content.
    private bool Whole(string folder, int fonts)
    {
        try
        {
            var lines = File.ReadAllLines(Path.Combine(folder,Fonts,"SHA256SUMS")).Select(l => l.Split("  ",2)).ToArray();
            if (lines.Any(l => l.Length != 2 || !File.Exists(Path.Combine(folder,Fonts,l[1]))) || lines.DistinctBy(l => l[1]).Count() != lines.Length ||
                lines.Count(l => !IsWaiting(l[1])) != fonts) return false;
            return targets.All(t => lines.SingleOrDefault(l => l[1] == t.Part + ".fnt") is not { } line ||
                Hash(File.ReadAllBytes(Path.Combine(folder,Fonts,line[1]))) == line[0] &&
                (line[0] != t.BuildSha256 || Hash(File.ReadAllBytes(Path.Combine(folder,Originals,line[1]))) == t.OriginalSha256));
        }
        catch (Exception e) when (AppPaths.IsFileError(e)) { return false; }
    }

    // Newest first.
    public IReadOnlyList<BackupInfo> List()
    {
        List<BackupInfo> found = [];
        foreach (string folder in Folders())
        {
            if (Describe(folder) is { Fonts: > 0 } info) found.Add(new(folder,info.Utc,info.Fonts,info.Complete && Whole(folder,info.Fonts)));
        }
        return found.OrderByDescending(b => b.Utc).ToArray();
    }

    // Found by content, so it does not matter which backup or which watch of this model it came from. Never from another model.
    public byte[]? Original(StageTarget target)
    {
        foreach (string path in Folders().Where(d => (Describe(d)?.Model ?? target.ModelPart) == target.ModelPart).SelectMany(d => (string[])[Path.Combine(d,Fonts,target.Part + ".fnt"),Path.Combine(d,Originals,target.Part + ".fnt")]))
        {
            try
            {
                if (!File.Exists(path) || new FileInfo(path).Length != target.OriginalBytes) continue;
                byte[] data = File.ReadAllBytes(path);
                if (Hash(data) == target.OriginalSha256) return data;
            }
            catch (Exception e) when (AppPaths.IsFileError(e)) { }
        }
        return null;
    }
}
