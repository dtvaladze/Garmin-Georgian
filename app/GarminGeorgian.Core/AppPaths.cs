namespace GarminGeorgian.Core;

// Not in Documents: Windows often syncs that folder to OneDrive, and Garmin's fonts would be uploaded.
public sealed record AppPaths(string Root)
{
    public string Backups => Path.Combine(Root,"Backups");
    public string Logs => Path.Combine(Root,"Logs");
    public string LogFile => Path.Combine(Logs,"log.jsonl");
    public string SettingsFile => Path.Combine(Root,"settings.json");

    public static AppPaths Default { get; } =
        new(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"GarminGeorgian"));

    internal static bool IsFileError(Exception e) => e is IOException or UnauthorizedAccessException;
}
