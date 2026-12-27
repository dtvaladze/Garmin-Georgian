using GarminInspect.Core;

namespace GarminStage.Core;

public sealed record SurveyFile(string Name, byte[]? Content, bool? ReadOnly, long? Size);
public sealed record SurveyPart(StageTarget Target, IReadOnlyList<SurveyFile> Imported, IReadOnlyList<SurveyFile> Waiting);

public sealed record StageSurvey(string? ModelPart, string? ModelName, string? Software, bool RightModel,
    int FontCount, long? FreeBytes, IReadOnlyList<SurveyPart> Parts, int OtherWaiting)
{
    public static StageSurvey Read(IReadOnlyMtpSource source, IReadOnlyList<StageTarget>? targets = null)
    {
        try
        {
            return Survey(source,targets?.ToArray() ?? StageTarget.Approved);
        }
        catch (Exception e) when (Mtp.Classify(e) is Failure.Disconnected or Failure.Busy or Failure.Denied)
        {
            throw new IOException(Stager.Error(e),e.HResult);
        }
        catch (Exception e)
        {
            throw new DeviceDataException("Could not complete the watch survey.")
                { WindowsError = (e as DeviceDataException)?.WindowsError };
        }
    }

    private static T? IfAllowed<T>(Func<T?> query) where T : struct
    {
        try { return query(); }
        catch (Exception e) when (Mtp.Classify(e) == Failure.Denied) { return null; }
    }

    private static StageSurvey Survey(IReadOnlyMtpSource source, IReadOnlyList<StageTarget> targets)
    {
        var found = new Discovery(source,new InspectOptions().MaxProbe).Locate();
        int count = found.Fonts.Count();
        if (found.Manifest is not { } xml) return new(null,null,null,false,count,null,[],0);
        var model = Stager.ReadManifest(source,xml);
        long? free = IfAllowed(() => source.FreeBytes(xml.Storage));
        if (model.PartNumber == null || targets.Count == 0 || targets.Any(t => t.ModelPart != model.PartNumber))
            return new(model.PartNumber,model.Description,model.SoftwareVersion,false,count,free,[],0);

        var layout = new StageDiscovery(source,targets[0].Part,targets).Locate();
        if (layout.Manifest != xml) throw new DeviceDataException("Device manifest changed.");
        var current = Stager.ReadManifest(source,layout.Manifest);
        if (current.PartNumber != model.PartNumber || current.SoftwareVersion != model.SoftwareVersion)
            throw new DeviceDataException("Watch details changed during the survey.");

        SurveyFile ReadFile(MtpObject file, bool waiting) =>
            new(file.Name,Stager.ReadContent(source,file,waiting),IfAllowed(() => source.ReadOnly(file.Handle)),file.Size);

        var waiting = layout.AllWaiting.Select(f => f.File).ToLookup(f => FontNames.Part(f.Name));
        var parts = targets.Select(t => new SurveyPart(t,layout.Imports[t.Part].Select(f => ReadFile(f,false)).ToArray(),
            waiting[t.Part].Select(f => ReadFile(f,true)).ToArray())).ToArray();
        int other = waiting.Where(group => targets.All(t => t.Part != group.Key)).Sum(group => group.Count());
        return new(model.PartNumber,model.Description,model.SoftwareVersion,true,count,free,parts,other);
    }
}
