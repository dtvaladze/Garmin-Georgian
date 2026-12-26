namespace GarminInspect.Core;

// InvalidDataException is sealed. Only this type carries diagnostics safe for display.
public sealed class DeviceDataException(string message) : IOException(message)
{
    // Windows' own error number, when a failed call caused this. Never device data.
    public int? WindowsError { get; init; }
}
