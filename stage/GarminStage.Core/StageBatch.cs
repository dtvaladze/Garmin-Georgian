using System.Collections.Immutable;
using GarminInspect.Core;

namespace GarminStage.Core;

public sealed record StageItem(StageTarget Target, ReadOnlyMemory<byte> Data);
public sealed record BatchResult(StageOutcome Outcome, StageReach Reach, StageTarget? At,
    IReadOnlyList<StagedFile> Staged, string Message);

public sealed class StageBatch(IReadOnlyList<StageTarget>? targets = null, bool allowOtherSoftware = false)
{
    private readonly IReadOnlyList<StageTarget> allTargets = targets?.ToArray() ?? StageTarget.Approved;

    public BatchResult Run(StageStep step, IReadOnlyList<StageItem> items, Func<IReadOnlyMtpSource> openRead,
        Func<StageTarget,IStagingWatch> openWrite, Action<StageTarget>? before = null,
        Action<StageTarget,StageResult>? after = null)
    {
        if (step is not (StageStep.Install or StageStep.Restore) || items.Count == 0)
            return new(StageOutcome.NotWritten,StageReach.NothingSent,null,[],"Invalid batch or step.");

        List<(StageItem Item,Stager Stager)> batch = [];
        HashSet<string> parts = [];
        long remaining = 0;
        foreach (var item in items)
        {
            if (item?.Target == null || !parts.Add(item.Target.Part))
                return new(StageOutcome.NotWritten,StageReach.NothingSent,item?.Target,[],"Missing or duplicate target.");
            var stager = new Stager(item.Target,allTargets,allowOtherSoftware);
            try
            {
                stager.RequireLocal(step,item.Data.Span,false);
            }
            catch (Exception e)
            {
                return new(StageOutcome.NotWritten,StageReach.NothingSent,item.Target,[],Stager.Error(e));
            }
            batch.Add((item,stager));
            remaining += item.Data.Length;
        }

        var baseline = new Stager.Baseline();
        var staged = ImmutableList<StagedFile>.Empty;
        foreach (var (item,stager) in batch)
        {
            var target = item.Target;
            try { before?.Invoke(target); }
            catch (Exception)
            {
                return new(StageOutcome.NotWritten,StageReach.NothingSent,target,staged,"Could not start the copy.");
            }

            remaining -= item.Data.Length;
            var result = stager.Run(step,openRead,() => openWrite(target),item.Data,false,new(staged,remaining),baseline);
            if (result.Staged != null) staged = staged.Add(result.Staged);
            try { after?.Invoke(target,result); }
            catch (Exception)
            {
                if (result.Outcome == StageOutcome.StagedVerified)
                    return new(StageOutcome.Unverified,result.Reach,target,staged,Stager.Warning);
            }
            if (result.Outcome != StageOutcome.StagedVerified)
                return new(result.Outcome,result.Reach,target,staged,result.Message);
        }

        try
        {
            using var source = openRead();
            batch[^1].Stager.ConfirmBatch(source,step,staged,baseline);
        }
        catch (Exception)
        {
            return new(StageOutcome.Unverified,StageReach.Committed,null,staged,Stager.Warning);
        }
        return new(StageOutcome.StagedVerified,StageReach.Committed,null,staged,"Waiting files verified. Imported fonts unchanged.");
    }
}
