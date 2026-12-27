using static Windows.Win32.PInvoke;
using static Windows.Win32.System.Power.EXECUTION_STATE;

namespace GarminGeorgian;

internal sealed class StayAwake : IDisposable
{
    public StayAwake() => SetThreadExecutionState(ES_CONTINUOUS | ES_SYSTEM_REQUIRED);
    public void Dispose() => SetThreadExecutionState(ES_CONTINUOUS);
}
