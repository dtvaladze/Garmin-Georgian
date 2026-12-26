using GarminInspect.Core;

namespace GarminInspect;

// The only entry point for other programs: finding watches and opening one read-only.
public static class ReadOnlyWatch
{
    public static IReadOnlyList<string> DeviceIds() => WpdSource.DeviceIds();
    public static IReadOnlyMtpSource Open(string id) => new WpdSource(id);
    public static IWatchReader OpenReader(string id) => new WpdSource(id);
}

// A read-only source that can also be made to ask the watch itself about one object.
public interface IWatchReader : IReadOnlyMtpSource
{
    // Null only if the watch says there is no such object. Any other failure throws.
    MtpObject? AskWatch(uint handle);
    // Objects Windows listed under an ID we cannot read. They are missing from Children.
    int UnreadableIds { get; }
}
