using System.Security.Cryptography;
using GarminInspect.Core;

namespace GarminStage.Core;

public sealed class Stager(StageTarget target, IReadOnlyList<StageTarget>? targets = null, bool allowOtherSoftware = false)
{
    private const long Reserve = 16 * 1024 * 1024;
    internal const string Warning = "Unverified. Do not restart or unplug the watch. Ask before the next step.";
    private readonly IReadOnlyList<StageTarget> allTargets = targets?.ToArray() ?? StageTarget.Approved;
    private sealed record Plan(StageLayout Layout, string? ImportedHash, string Report);
    private sealed class Refusal(string reason) : Exception
    {
        public string Reason => reason;
    }

    // Even a change from one known hash to the other invalidates the checks for this run.
    internal sealed class Baseline
    {
        private (MtpObject Ext,string Software)? watch;
        private readonly Dictionary<string,(MtpObject? File,string? Hash)> imports = [];
        private (long? Size,string? Hash)? waiting;

        public void CheckWatch(MtpObject ext, string software)
        {
            watch ??= (ext,software);
            if (watch != (ext,software)) throw new Refusal("Watch details changed between checks.");
        }

        public void CheckImport(string part, MtpObject? file, string? hash)
        {
            if (!imports.TryAdd(part,(file,hash)) && imports[part] != (file,hash))
                throw new Refusal("Imported font changed between checks.");
        }

        public void CheckWaiting(byte[]? content)
        {
            var current = (content?.LongLength,content == null ? null : Convert.ToHexStringLower(SHA256.HashData(content)));
            waiting ??= current;
            if (waiting != current) throw new Refusal("Waiting file changed between checks.");
        }
    }

    // Never pass through a message from a session, parser or local file operation.
    internal static string Error(Exception error) => error is Refusal refusal ? refusal.Reason :
        Mtp.Classify(error) switch
        {
            Failure.Disconnected => "Watch disconnected or not responding.",
            Failure.Denied or Failure.Busy => "Watch busy or access denied.",
            _ when error is DeviceDataException => "Incomplete or ambiguous device data. Cannot confirm GARMIN/ExtData.",
            _ => "Could not complete the check."
        };

    private StageTarget? FindTarget(string part) =>
        allTargets.Where(t => t.Part == part).ToArray() is [var found] ? found : null;

    internal void RequireLocal(StageStep step, ReadOnlySpan<byte> data, bool allowUnexpected)
    {
        if (FontNames.Part(target.WaitingName) is not string part || part != target.Part || FindTarget(part) != target ||
            !Enum.IsDefined(step) || allowUnexpected && step != StageStep.Restore)
            throw new Refusal("Invalid target or step.");
        if (step == StageStep.Discard)
        {
            if (!data.IsEmpty) throw new Refusal("Discard cannot send a local file.");
            return;
        }
        if (data.IsEmpty || data.Length > FontStream.Limit || data.Length != target.Size(step) ||
            Convert.ToHexStringLower(SHA256.HashData(data)) != target.Hash(step))
            throw new Refusal("Local file size or SHA-256 does not match.");
    }

    internal static DeviceModel ReadManifest(IReadOnlyMtpSource source, MtpObject xml)
    {
        if (xml.Size is < 0 or > DeviceXml.Limit) throw new Refusal("Invalid manifest size.");
        ReadPolicy.RequireAllowed(source,xml);
        using var buffer = new MemoryStream();
        source.Read(xml,buffer,DeviceXml.Limit);
        if (xml.Size.HasValue && buffer.Length != xml.Size) throw new Refusal("Incomplete manifest.");
        return DeviceXml.Parse(buffer.ToArray());
    }

    private StageLayout Locate(IReadOnlyMtpSource source, Baseline baseline, bool onlyTarget)
    {
        var layout = new StageDiscovery(source,target.Part,onlyTarget ? [target] : allTargets).Locate();
        var model = ReadManifest(source,layout.Manifest);
        if (model.PartNumber != target.ModelPart) throw new Refusal("Model part does not match.");
        if (model.SoftwareVersion == null || !allowOtherSoftware && model.SoftwareVersion != target.Software)
            throw new Refusal("Software version does not match.");
        baseline.CheckWatch(layout.Ext,model.SoftwareVersion);
        return layout;
    }

    private static bool ReadFont(IReadOnlyMtpSource source, MtpObject file, Stream sink, bool allowUnreadable, bool anySize = false)
    {
        ReadPolicy.RequireAllowed(source,file);
        if (file.Size is < 0 or > FontStream.Limit) throw new Refusal("Invalid font size.");
        try { source.Read(file,sink,FontStream.Limit); }
        // Only a clean refusal to read can be overridden. Never continue an interrupted transfer.
        catch (Exception e) when (allowUnreadable && sink.Length == 0 && e is not DeviceDataException &&
            (Mtp.Classify(e) == Failure.Denied || e is IOException and not EndOfStreamException && Mtp.Classify(e) == Failure.Other))
        {
            return false;
        }
        if (sink.Length > FontStream.Limit) throw new Refusal("Invalid font size.");
        // For a waiting file the rules compare the sizes. A broken copy can be listed with the size that was announced.
        if (!anySize && file.Size.HasValue && sink.Length != file.Size) throw new Refusal("Incomplete font read.");
        return true;
    }

    internal static byte[]? ReadContent(IReadOnlyMtpSource source, MtpObject file, bool waiting)
    {
        using var sink = new MemoryStream();
        return ReadFont(source,file,sink,allowUnreadable:true,anySize:waiting) ? sink.ToArray() : null;
    }

    private static string? ReadHash(IReadOnlyMtpSource source, MtpObject file, bool allowUnreadable = false)
    {
        using var sink = new FontStream(binary:false,hash:true);
        return ReadFont(source,file,sink,allowUnreadable) ? sink.Finish().Sha256 : null;
    }

    private bool MayRemove(MtpObject file, byte[]? content, StageContext context) =>
        WaitingRules.MayRemove(WaitingRules.Classify(target,file.Name,content,context.KnownFiles ?? [],context.Interrupted,file.Size));

    private string Content(string? hash) =>
        hash == target.OriginalSha256 ? "original" : hash == target.BuildSha256 ? "build" : "other content";

    private void ConfirmWaiting(IReadOnlyMtpSource source, StageLayout layout, StageStep step,
        IReadOnlyList<StagedFile> expected)
    {
        if (layout.AllWaiting.Length != expected.Count)
            throw new Refusal("Unexpected or missing waiting file.");
        var found = layout.AllWaiting.ToDictionary(f => f.File.Handle);
        HashSet<string> parts = [];
        foreach (var copy in expected)
        {
            var part = FindTarget(copy.Part);
            if (part == null || !parts.Add(copy.Part) || copy.Name != part.WaitingName ||
                copy.Size != part.Size(step) || copy.Sha256 != part.Hash(step) ||
                copy.Handle == 0 || !layout.Handles.Contains(copy.Handle) || !found.Remove(copy.Handle,out var entry))
                throw new Refusal("Unexpected or missing waiting file.");

            var file = entry.File;
            var exact = new MtpObject(copy.Handle,layout.Ext.Storage,layout.Ext.Handle,copy.Name,false,copy.Size);
            // Windows may not know the size. A writing session has the watch itself confirm every detail.
            if (file with { Size = file.Size ?? copy.Size } != exact ||
                source is IStagingWatch watch && watch.AskWatch(copy.Handle) != exact ||
                ReadHash(source,file) != copy.Sha256)
                throw new Refusal("A waiting file could not be verified.");
        }
    }

    private void CheckWaiting(IReadOnlyMtpSource source, StageLayout layout, StageStep step, StageContext context,
        Baseline baseline)
    {
        if (step == StageStep.Discard)
        {
            if (layout.Waiting is not [var found] || found.File.Name != target.WaitingName)
                throw new Refusal("Discard needs exactly one waiting file with the exact long name.");
            var content = ReadContent(source,found.File,waiting:true);
            if (!MayRemove(found.File,content,context))
                throw new Refusal("Waiting file content could not be confirmed.");
            baseline.CheckWaiting(content);
            // Imported fonts are read-only. Never touch anything the watch protects.
            if (source.ReadOnly(found.File.Handle) != false)
                throw new Refusal("The waiting file is read-only, or the watch does not say.");
            return;
        }
        if (context.Earlier.Count == 0 && layout.AllWaiting.Any(f =>
            allTargets.Any(t => t.Part != target.Part && t.Part == FontNames.Part(f.File.Name))))
            throw new Refusal("Another approved part has a waiting file.");
        if (layout.Waiting.Length == 0)
        {
            ConfirmWaiting(source,layout,step,context.Earlier);
            return;
        }
        string contents;
        try
        {
            contents = string.Join(", ",layout.Waiting.Select(f => Content(ReadHash(source,f.File))).Distinct());
        }
        catch (Exception) { throw new Refusal("A waiting file exists. Its content could not be verified."); }
        throw new Refusal("Waiting file found (" + contents + ").");
    }

    private static string? ReadImport(IReadOnlyMtpSource source, StageLayout layout, StageTarget part,
        Baseline baseline, bool allowUnexpected = false)
    {
        var files = layout.Imports[part.Part].ToArray();
        if (files.Length == 0 && allowUnexpected)
        {
            baseline.CheckImport(part.Part,null,null);
            return null;
        }
        if (files is not [var file] || file.Name != part.Part + ".fnt")
            throw new Refusal("Expected exactly one imported font for this part.");
        string? hash = ReadHash(source,file,allowUnexpected);
        baseline.CheckImport(part.Part,file,hash);
        return hash;
    }

    private void CheckOtherImports(IReadOnlyMtpSource source, StageLayout layout, Baseline baseline)
    {
        foreach (var other in allTargets)
        {
            if (other.Part == target.Part) continue;
            string? hash = ReadImport(source,layout,other,baseline);
            if (hash != other.OriginalSha256 && hash != other.BuildSha256)
                throw new Refusal("Another imported font is unknown.");
        }
    }

    private string? CheckImported(IReadOnlyMtpSource source, StageLayout layout, StageStep step,
        bool allowUnexpected, Baseline baseline)
    {
        string? hash = ReadImport(source,layout,target,baseline,allowUnexpected);
        if (step == StageStep.Install && hash != target.OriginalSha256)
            throw new Refusal("Imported font is not the original.");
        if (step == StageStep.Restore)
        {
            if (hash == target.OriginalSha256) throw new Refusal("Nothing to restore. The original is already imported.");
            if (hash != target.BuildSha256 && !allowUnexpected)
                throw new Refusal("Imported font does not match the build.");
        }
        if (step != StageStep.Discard && !allowUnexpected) CheckOtherImports(source,layout,baseline);
        return hash;
    }

    private Plan Prepare(IReadOnlyMtpSource source, StageStep step, ReadOnlySpan<byte> data, bool allowUnexpected,
        StageContext context, Baseline baseline)
    {
        RequireLocal(step,data,allowUnexpected);
        var layout = Locate(source,baseline,step == StageStep.Discard || allowUnexpected);
        CheckWaiting(source,layout,step,context,baseline);
        string? hash = CheckImported(source,layout,step,allowUnexpected,baseline);
        List<string> report = [];
        if (step == StageStep.Install) report.Add("Local file size and SHA-256 match the approved build.");
        if (step == StageStep.Restore) report.Add("Local file size and SHA-256 match the original.");
        report.Add(allowOtherSoftware ? "Model part matches. Software version checked." :
            "Model part and software match. Found GARMIN/ExtData.");
        report.Add(hash == null ? "Imported font missing or unreadable. Restore will be unverified." :
            "Imported font read completely and hashed (" + Content(hash) + ").");
        if (step == StageStep.Discard)
            report.Add("One waiting file has the exact name and passed the removal checks.");
        else
        {
            report.Add(context.Earlier.Count == 0 ? "No waiting file in either listing." : "Earlier waiting files verified.");
            if (context.BytesToFollow < 0 || source.FreeBytes(layout.Ext.Storage) is not long free ||
                free < data.Length + Reserve || free - data.Length - Reserve < context.BytesToFollow)
                throw new Refusal("Free space unknown or below the remaining file sizes plus 16 MiB.");
            report.Add("Free space covers the remaining files plus 16 MiB.");
        }
        return new(layout,hash,string.Join(Environment.NewLine,report));
    }

    public StageCheck Check(IReadOnlyMtpSource source, StageStep step, ReadOnlyMemory<byte> data = default,
        bool allowUnexpected = false, StageContext? context = null)
    {
        try { return new(true,Prepare(source,step,data.Span,allowUnexpected,context ?? new([]),new()).Report); }
        catch (Exception e) { return new(false,Error(e)); }
    }

    private static void RequireDirectory(IReadOnlyMtpSource source, MtpObject ext)
    {
        if (source.ObjectInfo(ext.Handle) != ext || source.ObjectInfo(ext.Parent) is not { } root ||
            !ReadPolicy.IsGarmin(root) || !ReadPolicy.IsExtData(ext,root))
            throw new Refusal("GARMIN/ExtData changed.");
    }

    private bool Verify(IStagingWatch watch, Plan before, StageStep step, StagedFile? staged,
        bool allowUnexpected, StageContext context, Baseline baseline)
    {
        var after = Locate(watch,baseline,step == StageStep.Discard || allowUnexpected);
        if (step == StageStep.Discard)
        {
            uint deleted = before.Layout.Waiting.Single().File.Handle;
            if (after.Waiting.Length != 0 || after.Handles.Contains(deleted) || watch.AskWatch(deleted) != null)
                return false;
        }
        else
        {
            if (staged == null || before.Layout.Handles.Contains(staged.Handle)) return false;
            ConfirmWaiting(watch,after,step,[.. context.Earlier,staged]);
        }
        return before.ImportedHash != null &&
            CheckImported(watch,after,step,allowUnexpected,baseline) == before.ImportedHash;
    }

    internal void ConfirmBatch(IReadOnlyMtpSource source, StageStep step, IReadOnlyList<StagedFile> staged,
        Baseline baseline)
    {
        var layout = Locate(source,baseline,onlyTarget:false);
        ConfirmWaiting(source,layout,step,staged);
        CheckImported(source,layout,step,false,baseline);
    }

    // The copy is already verified. Nothing that happens here may change that result.
    private static string Discardable(IStagingWatch watch, uint handle)
    {
        bool? readOnly = null;
        try { readOnly = watch.ReadOnly(handle); }
        catch (Exception) { }
        return readOnly switch
        {
            false => "",
            true => " It cannot be discarded before the restart: the watch protects it.",
            null => " Whether it can be discarded before the restart is unknown."
        };
    }

    public StageResult Run(StageStep step, Func<IReadOnlyMtpSource> openRead, Func<IStagingWatch> openWrite,
        ReadOnlyMemory<byte> data = default, bool allowUnexpected = false, StageContext? context = null) =>
        Run(step,openRead,openWrite,data,allowUnexpected,context,new Baseline());

    internal StageResult Run(StageStep step, Func<IReadOnlyMtpSource> openRead, Func<IStagingWatch> openWrite,
        ReadOnlyMemory<byte> data, bool allowUnexpected, StageContext? context, Baseline baseline)
    {
        bool deleting = false;
        var reach = StageReach.NothingSent;
        try
        {
            // Both sessions check the same private bytes that will be sent.
            byte[] bytes = data.ToArray();
            context = context == null ? new([]) : context with
            {
                Earlier = context.Earlier.ToArray(),
                KnownFiles = step == StageStep.Discard
                    ? context.KnownFiles?.Select(f => (ReadOnlyMemory<byte>)f.ToArray()).ToArray() : null
            };
            Plan first;
            using (var source = openRead())
                first = Prepare(source,step,bytes,allowUnexpected,context,baseline);

            using var watch = openWrite();
            var plan = Prepare(watch,step,bytes,allowUnexpected,context,baseline);
            var ext = plan.Layout.Ext;
            if (!first.Layout.Waiting.SequenceEqual(plan.Layout.Waiting))
                throw new Refusal("Watch contents changed between sessions.");
            RequireDirectory(watch,ext);
            StagedFile? staged = null;
            if (step == StageStep.Discard)
            {
                var file = plan.Layout.Waiting.Single().File;
                // The imported font was read after the ownership check. A replacement could have the same name and size.
                var content = ReadContent(watch,file,waiting:true);
                baseline.CheckWaiting(content);
                ReadPolicy.RequireAllowed(watch,file);
                if (watch.AskWatch(file.Handle) is not { Size: not null } own || own with { Size = null } != file with { Size = null } ||
                    !MayRemove(own,content,context) ||
                    watch.ReadOnly(file.Handle) != false)
                    throw new Refusal("The watch does not confirm the waiting file.");
                deleting = true;
                watch.Delete(file);
            }
            else
            {
                reach = StageReach.Started;
                uint handle = watch.Create(ext.Storage,ext.Handle,target.WaitingName,bytes);
                reach = StageReach.Committed;
                staged = new(target.Part,handle,target.WaitingName,target.Size(step),target.Hash(step));
            }
            if (!Verify(watch,plan,step,staged,allowUnexpected,context,baseline))
                return new(StageOutcome.Unverified,Warning,reach);
            return staged == null
                ? new(StageOutcome.Discarded,"Waiting file discarded. Imported font unchanged.")
                : new(StageOutcome.StagedVerified,"Waiting file staged and verified. Imported font unchanged." +
                    Discardable(watch,staged.Handle),reach,staged);
        }
        catch (Exception e)
        {
            if (deleting || reach != StageReach.NothingSent) return new(StageOutcome.Unverified,Warning,reach);
            return new(step == StageStep.Discard ? StageOutcome.NotDeleted : StageOutcome.NotWritten,Error(e));
        }
    }
}
