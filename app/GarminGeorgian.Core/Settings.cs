using System.Text.Json;

namespace GarminGeorgian.Core;

public enum Language { Georgian, English }

public sealed class Settings
{
    private readonly string path;
    private Language? language;

    public Settings(string path)
    {
        this.path = path;
        try
        {
            using var json = JsonDocument.Parse(File.ReadAllText(path));
            if (json.RootElement is { ValueKind: JsonValueKind.Object } root && root.TryGetProperty("language",out var value) &&
                value.ValueKind == JsonValueKind.String && Enum.TryParse(value.GetString(),out Language known) && Enum.IsDefined(known))
                language = known;
        }
        catch (Exception e) when (AppPaths.IsFileError(e) || e is JsonException) { }
    }

    public Language? Language
    {
        get => language;
        set
        {
            language = value;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(path,JsonSerializer.Serialize(new { language = value?.ToString() }));
            }
            catch (Exception e) when (AppPaths.IsFileError(e)) { }   // The choice still holds until the app closes.
        }
    }
}
