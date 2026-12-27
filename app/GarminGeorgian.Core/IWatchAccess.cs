using GarminInspect.Core;
using GarminStage.Core;

namespace GarminGeorgian.Core;

// The app's only way to a watch. The window supplies Windows' version, tests a simulated one.
public interface IWatchAccess
{
    IReadOnlyList<string> DeviceIds();
    IReadOnlyMtpSource OpenRead(string id);
    IStagingWatch OpenWrite(string id, StageTarget target);
}
