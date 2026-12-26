using GarminInspect.Core;

namespace GarminInspect;

internal static class Program
{
    [MTAThread]
    public static int Main(string[] args) => Cli.Run(args, DateTimeOffset.UtcNow,
        WpdSource.DeviceIds, id => new WpdSource(id), Console.Out, Console.Error);
}
