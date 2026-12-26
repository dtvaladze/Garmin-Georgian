using GarminInspect;
using GarminStage.Core;

namespace GarminStage;

internal static class Program
{
    [MTAThread]
    public static int Main(string[] args) => StageCli.Run(args, ReadOnlyWatch.DeviceIds,
        ReadOnlyWatch.Open, (id,target) => new WpdStagingWatch(id,target), Console.Out, Console.Error);
}
