using System.Text;

namespace GarminInspect.Core;

public sealed record InspectOptions(int MaxProbe = 8192, bool Hash = true, bool ExportFonts = false);

public static class Inspector
{
    public static InspectionReport Run(IReadOnlyMtpSource source, DateTimeOffset now, InspectOptions options, string directory)
    {
        var output = Directory.CreateDirectory(Path.GetFullPath(directory));
        if (output.Attributes.HasFlag(FileAttributes.ReparsePoint) || output.EnumerateFileSystemInfos().Any())
            throw new IOException("Output directory must be empty.");
        string? export = null;
        if (options.ExportFonts)
        {
            var fonts = output.CreateSubdirectory("fonts");
            if (fonts.Attributes.HasFlag(FileAttributes.ReparsePoint)) throw new IOException("Unsafe export directory.");
            export = fonts.FullName;
        }
        var sums = new StringBuilder();
        var report = Collect(source,now,options,export,sums);
        if (export != null) WriteNew(Path.Combine(export,"SHA256SUMS"),sums.ToString());
        WriteNew(Path.Combine(output.FullName,"report.json"),report.Json());
        WriteNew(Path.Combine(output.FullName,"report.md"),report.Markdown());
        return report;
    }

    private static void WriteNew(string path, string contents)
    {
        using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        file.Write(Encoding.UTF8.GetBytes(contents));
    }

    public static InspectionReport Inspect(IReadOnlyMtpSource source, DateTimeOffset now, InspectOptions options)
    {
        if (options.ExportFonts) throw new ArgumentException("Export needs an output directory.");
        return Collect(source,now,options,null,new StringBuilder());
    }

    private static InspectionReport Collect(IReadOnlyMtpSource source, DateTimeOffset now, InspectOptions options,
        string? export, StringBuilder sums)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(options.MaxProbe);
        var layout = new Discovery(source,options.MaxProbe).Locate();
        DeviceModel? model = null;
        if (layout.Manifest is { } manifest)
        {
            if (manifest.Size > DeviceXml.Limit) throw new DeviceDataException("Oversized manifest.");
            using var memory = new MemoryStream();
            source.Read(manifest,memory,DeviceXml.Limit);
            model = DeviceXml.Parse(memory.ToArray());
        }

        // Asked before the first font: a connection lost here must not cost a finished export.
        long? free = layout.Manifest is { } m ? FreeSpace(source,m.Storage) : null;

        List<FontResult> results = [];
        // Preserve the manifest part in the model. Only the filename establishes
        // the relationship between a staged update and an imported resource.
        var declarations = (model?.UpdateFiles ?? []).ToLookup(
            d => FontNames.Part(d.FileName) ?? d.FileName,StringComparer.OrdinalIgnoreCase);
        var matched = new HashSet<UpdateFile>();
        var read = new HashSet<UpdateFile>();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        bool lost = false;
        foreach (var found in layout.Fonts.OrderBy(f => f.File.Name,StringComparer.Ordinal))
        {
            string name = found.File.Name;
            if (!names.Add(name)) throw new DeviceDataException("Ambiguous resource names.");
            string? part = FontNames.Part(name);
            var updates = declarations[part ?? name].Where(d => Matches(d.FileName,name)).ToArray();
            matched.UnionWith(updates);
            var update = updates.FirstOrDefault();
            bool? readOnly = null;
            try { if (!lost) readOnly = source.ReadOnly(found.File.Handle); }
            catch (Exception e) when (Mtp.Classify(e) == Failure.Disconnected) { lost = true; }
            var font = new FontResult(part,update?.FileName,update?.Version,name,
                name.EndsWith(".tmp",StringComparison.OrdinalIgnoreCase),found.Hidden,
                readOnly,found.File.Size);
            var result = lost
                ? font with { Status = "visible_unreadable", Reason = "Not read. The connection failed earlier.", BytesRead = 0 }
                : ReadFont(source,found.File,font,options.Hash,export,sums,out lost);
            results.Add(result);
            // A staged .tmp and its imported .fnt may satisfy the same declaration.
            if (result.Status is "read" or "not_hashed") read.UnionWith(updates);
        }
        foreach (var d in (model?.UpdateFiles ?? []).Except(matched))
            results.Add(new(d.PartNumber,d.FileName,d.Version,null,false,null,null,null));

        return new InspectionReport(now,model,layout.Info,results,read.Count,free);
    }

    private static long? FreeSpace(IReadOnlyMtpSource source, uint storage)
    {
        try { return source.FreeBytes(storage); }
        catch (Exception e) when (Mtp.Classify(e) == Failure.Denied) { return null; }
    }

    private static bool Matches(string declared, string found) =>
        declared.AsSpan(^4).Equals(found.AsSpan(^4),StringComparison.OrdinalIgnoreCase) ||
        (declared.EndsWith(".tmp",StringComparison.OrdinalIgnoreCase) && found.EndsWith(".fnt",StringComparison.OrdinalIgnoreCase));

    private static FontResult ReadFont(IReadOnlyMtpSource source, MtpObject file, FontResult font, bool hash,
        string? export, StringBuilder sums, out bool lost)
    {
        lost = false;
        string? path = export == null ? null : FontNames.ExportPath(export,file.Name);
        FileStream? backup = path == null ? null : new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None);
        bool keep = false;
        try
        {
            var container = Path.GetExtension(file.Name).ToLowerInvariant() switch
            {
                ".bin" => FontContainer.GarminBinary,
                ".ttf" => FontContainer.TrueType,
                _ => FontContainer.Bitmap
            };
            using var sink = new FontStream(container,hash || backup != null,backup);
            try { source.Read(file,sink,FontStream.Limit); }
            catch (Exception e)
            {
                // After a lost connection or an unfinished transfer the session must not be used again.
                lost = Mtp.Classify(e) == Failure.Disconnected || e is DeviceDataException { WindowsError: not null };
                string code = $" (0x{(e as DeviceDataException)?.WindowsError ?? e.HResult:X8}).";
                // Only fixed diagnostics and error numbers cross the device boundary.
                string reason = Mtp.Classify(e) switch
                {
                    Failure.Denied => "Read access denied" + code,
                    Failure.Busy => Cli.Busy,
                    Failure.Disconnected => "Device disconnected or not responding" + code,
                    Failure.Missing => "Resource disappeared" + code,
                    _ when lost => "Unfinished transfer" + code,
                    _ => e is DeviceDataException or InvalidDataException
                        ? "Invalid resource or size limit exceeded." : "Resource read failed" + code
                };
                return font with { Status = "visible_unreadable", Reason = reason, BytesRead = sink.Length };
            }

            var (metadata,sha) = sink.Finish();
            bool mismatch = file.Size.HasValue && file.Size != sink.Length;
            string status = mismatch ? "size_mismatch" : sink.Length == 0 ? "empty" : hash ? "read" : "not_hashed";
            if (backup != null && !mismatch)
            {
                backup.Flush();
                sums.Append(sha).Append("  ").Append(file.Name).Append('\n');
                keep = true;
            }
            return font with
            {
                Status = status, BytesRead = sink.Length, Sha256 = hash ? sha : null,
                Metadata = sink.Length == 0 ? null : metadata
            };
        }
        finally
        {
            // Closing can fail on a full disk. Never leave a partial font behind.
            try { backup?.Dispose(); }
            finally { if (backup != null && !keep) File.Delete(path!); }
        }
    }
}
