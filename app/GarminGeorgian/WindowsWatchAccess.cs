using GarminGeorgian.Core;
using GarminInspect;
using GarminInspect.Core;
using GarminStage;
using GarminStage.Core;

namespace GarminGeorgian;

internal sealed class WindowsWatchAccess : IWatchAccess
{
    public IReadOnlyList<string> DeviceIds() => ReadOnlyWatch.DeviceIds().Where(Mtp.IsGarmin).ToArray();
    public IReadOnlyMtpSource OpenRead(string id) => ReadOnlyWatch.Open(id);
    public IStagingWatch OpenWrite(string id, StageTarget target) => StagingWatch.Open(id,target);
}
