using System.Security.Cryptography;
using GarminInspect.Core;

namespace GarminStage.Core;

public sealed class Stager(StageTarget target, IReadOnlyList<StageTarget>? targets = null)
{
    private const long Reserve = 16 * 1024 * 1024;
    private const string Warning = "Unverified. Do not restart or unplug the watch. Ask before the next step.";
    private sealed record Plan(StageLayout Layout, string? ImportedHash, string Report);
    private sealed class Refusal(string reason) : Exception
    {
        public string Reason => reason;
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

    internal void RequireLocal(StageStep step, ReadOnlySpan<byte> data, bool allowUnexpected)
    {
        if (FontNames.Part(target.WaitingName) is not string part || part != target.Part || !Enum.IsDefined(step) ||
            allowUnexpected && step != StageStep.Restore)
            throw new Refusal("Invalid target or step.");
        if (step == StageStep.Discard)
        {
            if (!data.IsEmpty) throw new Refusal("Discard takes no local file.");
            return;
        }
        if (data.IsEmpty || data.Length > FontStream.Limit || data.Length != target.Size(step) ||
            Convert.ToHexStringLower(SHA256.HashData(data)) != target.Hash(step))
            throw new Refusal("Local file size or SHA-256 does not match.");
    }

    private StageLayout Locate(IReadOnlyMtpSource source)
    {
        var layout = new StageDiscovery(source,target.Part,targets ?? StageTarget.Approved).Locate();
        var xml = layout.Manifest;
        if (xml.Size is < 0 or > DeviceXml.Limit) throw new Refusal("Invalid manifest size.");
        ReadPolicy.RequireAllowed(source,xml);
        using var buffer = new MemoryStream();
        source.Read(xml,buffer,DeviceXml.Limit);
        if (xml.Size.HasValue && buffer.Length != xml.Size) throw new Refusal("Incomplete manifest.");
        var model = DeviceXml.Parse(buffer.ToArray());
        if (model.PartNumber != target.ModelPart) throw new Refusal("Model part does not match.");
        if (model.SoftwareVersion != target.Software) throw new Refusal("Software version does not match.");
        return layout;
    }

    private static string? ReadHash(IReadOnlyMtpSource source, MtpObject file, bool allowUnreadable = false)
    {
        ReadPolicy.RequireAllowed(source,file);
        if (file.Size is < 0 or > FontStream.Limit) throw new Refusal("Invalid font size.");
        using var sink = new FontStream(binary:false,hash:true);
        try { source.Read(file,sink,FontStream.Limit); }
        // Only a clean refusal to read can be overridden. Never continue an interrupted transfer.
        catch (Exception e) when (allowUnreadable && sink.Length == 0 && e is not DeviceDataException &&
            (Mtp.Classify(e) == Failure.Denied || e is IOException and not EndOfStreamException && Mtp.Classify(e) == Failure.Other))
        {
            return null;
        }
        if (file.Size.HasValue && sink.Length != file.Size) throw new Refusal("Incomplete font read.");
        return sink.Finish().Sha256;
    }

    private string Content(string? hash) =>
        hash == target.OriginalSha256 ? "original" : hash == target.BuildSha256 ? "build" : "other content";

    private void CheckWaiting(IReadOnlyMtpSource source, StageLayout layout, StageStep step)
    {
        if (step == StageStep.Discard)
        {
            if (layout.Waiting is not [var found] || found.File.Name != target.WaitingName)
                throw new Refusal("Discard needs exactly one waiting file with the exact long name.");
            // Imported fonts are read-only. Never touch anything the watch protects.
            if (source.ReadOnly(found.File.Handle) != false)
                throw new Refusal("The waiting file is read-only, or the watch does not say.");
            return;
        }
        if (layout.OtherWaiting)
            throw new Refusal("Another approved part has a waiting file. Only one change per restart is allowed.");
        if (layout.Waiting.Length == 0) return;
        string contents;
        try
        {
            contents = string.Join(", ",layout.Waiting.Select(f => Content(ReadHash(source,f.File))).Distinct());
        }
        catch (Exception) { throw new Refusal("A waiting file exists. Its content could not be verified."); }
        throw new Refusal("Waiting file found (" + contents + ").");
    }

    private string? CheckImported(IReadOnlyMtpSource source, StageLayout layout, StageStep step, bool allowUnexpected)
    {
        if (layout.Imported.Length == 0 && allowUnexpected) return null;
        if (layout.Imported is not [var file] || file.Name != target.Part + ".fnt")
            throw new Refusal("Expected exactly one imported font for this part.");
        string? hash = ReadHash(source,file,allowUnexpected);
        if (step == StageStep.Install && hash != target.OriginalSha256)
            throw new Refusal("Imported font is not the original.");
        if (step == StageStep.Restore)
        {
            if (hash == target.OriginalSha256) throw new Refusal("Nothing to restore. The original is already imported.");
            if (hash != target.BuildSha256 && !allowUnexpected)
                throw new Refusal("Imported font does not match the build.");
        }
        return hash;
    }

    private Plan Prepare(IReadOnlyMtpSource source, StageStep step, ReadOnlySpan<byte> data, bool allowUnexpected)
    {
        RequireLocal(step,data,allowUnexpected);
        var layout = Locate(source);
        CheckWaiting(source,layout,step);
        string? hash = CheckImported(source,layout,step,allowUnexpected);
        List<string> report = [];
        if (step == StageStep.Install) report.Add("Local file size and SHA-256 match the approved build.");
        if (step == StageStep.Restore) report.Add("Local file size and SHA-256 match the original.");
        report.Add("Model part and software match. Found GARMIN/ExtData.");
        report.Add(hash == null ? "Imported font missing or unreadable. Restore will be unverified." :
            "Imported font read completely and hashed (" + Content(hash) + ").");
        if (step == StageStep.Discard)
            report.Add("One waiting file has the exact name.");
        else
        {
            report.Add("No waiting file in either listing.");
            if (source.FreeBytes(layout.Ext.Storage) is not long free || free < data.Length + Reserve)
                throw new Refusal("Free space unknown or below the file size plus 16 MiB.");
            report.Add("Free space covers the file plus 16 MiB.");
        }
        return new(layout,hash,string.Join(Environment.NewLine,report));
    }

    public StageCheck Check(IReadOnlyMtpSource source, StageStep step, ReadOnlyMemory<byte> data = default,
        bool allowUnexpected = false)
    {
        try { return new(true,Prepare(source,step,data.Span,allowUnexpected).Report); }
        catch (Exception e) { return new(false,Error(e)); }
    }

    private static void RequireDirectory(IReadOnlyMtpSource source, MtpObject ext)
    {
        if (source.ObjectInfo(ext.Handle) != ext || source.ObjectInfo(ext.Parent) is not { } root ||
            !ReadPolicy.IsGarmin(root) || !ReadPolicy.IsExtData(ext,root))
            throw new Refusal("GARMIN/ExtData changed.");
    }

    private bool Verify(IStagingWatch watch, Plan before, StageStep step, uint handle)
    {
        var ext = before.Layout.Ext;
        var after = Locate(watch);
        if (after.Ext != ext) return false;
        if (step == StageStep.Discard)
        {
            uint deleted = before.Layout.Waiting.Single().File.Handle;
            if (after.Waiting.Length != 0 || after.Handles.Contains(deleted) || watch.AskWatch(deleted) != null)
                return false;
        }
        else
        {
            if (after.OtherWaiting || handle == 0 || before.Layout.Handles.Contains(handle) || !after.Handles.Contains(handle))
                return false;
            var expected = new MtpObject(handle,ext.Storage,ext.Handle,target.WaitingName,false,target.Size(step));
            // Windows may not know the size. The watch itself must confirm every detail.
            if (after.Waiting is not [var found] || found.File with { Size = found.File.Size ?? expected.Size } != expected ||
                watch.AskWatch(handle) != expected || ReadHash(watch,found.File) != target.Hash(step)) return false;
        }
        return before.ImportedHash != null && after.Imported is [var file] &&
            file.Name == target.Part + ".fnt" && ReadHash(watch,file) == before.ImportedHash;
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
        ReadOnlyMemory<byte> data = default, bool allowUnexpected = false)
    {
        bool attempted = false;
        try
        {
            // Both sessions check the same private bytes that will be sent.
            byte[] bytes = data.ToArray();
            Plan first;
            using (var source = openRead())
                first = Prepare(source,step,bytes,allowUnexpected);

            using var watch = openWrite();
            var plan = Prepare(watch,step,bytes,allowUnexpected);
            var ext = plan.Layout.Ext;
            if (first.Layout.Ext != ext || first.ImportedHash != plan.ImportedHash ||
                !first.Layout.Imported.SequenceEqual(plan.Layout.Imported) ||
                !first.Layout.Waiting.SequenceEqual(plan.Layout.Waiting))
                throw new Refusal("Watch contents changed between sessions.");
            RequireDirectory(watch,ext);
            uint handle = 0;
            if (step == StageStep.Discard)
            {
                var file = plan.Layout.Waiting.Single().File;
                ReadPolicy.RequireAllowed(watch,file);
                if (watch.AskWatch(file.Handle) is not { } own || own with { Size = null } != file with { Size = null } ||
                    watch.ReadOnly(file.Handle) != false)
                    throw new Refusal("The watch does not confirm the waiting file.");
                attempted = true;
                watch.Delete(file);
            }
            else
            {
                attempted = true;
                handle = watch.Create(ext.Storage,ext.Handle,target.WaitingName,bytes);
            }
            if (!Verify(watch,plan,step,handle)) return new(StageOutcome.Unverified,Warning);
            return step == StageStep.Discard
                ? new(StageOutcome.Discarded,"Waiting file discarded. Imported font unchanged.")
                : new(StageOutcome.StagedVerified,"Waiting file staged and verified. Imported font unchanged." +
                    Discardable(watch,handle));
        }
        catch (Exception e)
        {
            if (attempted) return new(StageOutcome.Unverified,Warning);
            return new(step == StageStep.Discard ? StageOutcome.NotDeleted : StageOutcome.NotWritten,Error(e));
        }
    }
}
