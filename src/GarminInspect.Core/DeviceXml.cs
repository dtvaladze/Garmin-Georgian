using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace GarminInspect.Core;

// Garmin names and manifest layout from georgian-for-garmin (MIT), names.rs and garmin_device.rs.
public static partial class FontNames
{
    [GeneratedRegex(@"\A(?:(?:006-D[0-9]{4}-[0-9]{2}|D[0-9]{6})\.(?:fnt|tmp|bin)|" +
        @"(?:Oswald|Roboto)-(?:Regular|Medium|SemiBold|Bold)\.ttf)\z",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Resource();

    public static bool IsResource(string name) =>
        name.Length is >= 11 and <= 19 && name.All(char.IsAscii) && Resource().IsMatch(name);

    public static string? Part(string name)
    {
        if (!IsResource(name) || name.EndsWith(".ttf",StringComparison.OrdinalIgnoreCase)) return null;
        return name.Length == 11 ? $"006-D{name[1..5]}-{name[5..7]}" : name[..12].ToUpperInvariant();
    }

    public static string ExportPath(string directory, string name)
    {
        if (!IsResource(name)) throw new ArgumentException("Invalid resource name.");
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
        var path = Path.GetFullPath(name,root);
        if (!string.Equals(Path.GetDirectoryName(path),root,StringComparison.Ordinal))
            throw new ArgumentException("Invalid output path.");
        return path;
    }

    internal static string Version(uint version) =>
        FormattableString.Invariant($"{version / 100}.{version % 100:D2}");
}

public record UpdateFile(string? PartNumber, string FileName, string? Version);
public record DeviceModel(string? PartNumber, string? Description, string? SoftwareVersion,
    IReadOnlyList<UpdateFile> UpdateFiles);

public static partial class DeviceXml
{
    public const int Limit = 4 * 1024 * 1024;

    [GeneratedRegex(@"\A[0-9]{3}-[A-Za-z0-9]{5}-[0-9]{2}\z")]
    private static partial Regex ModelPart();

    private static string? Description(XElement? element)
    {
        if (element is not { HasElements: false }) return null;
        string value = element.Value.Trim(' ');
        if (value.Length > 128) return null;
        int digits = 0;
        foreach (var rune in value.EnumerateRunes())
        {
            if (Rune.IsDigit(rune))
            {
                if (++digits >= 5) return null;
                continue;
            }
            digits = 0;
            if (!Rune.IsLetter(rune) && (!rune.IsBmp || !" -,.()/®™+'\"".Contains((char)rune.Value)))
                return null;
        }
        return value;
    }

    public static DeviceModel Parse(byte[] bytes)
    {
        if (bytes.Length > Limit) throw new DeviceDataException("Manifest exceeds 4 MiB.");
        try
        {
            using var stream = new MemoryStream(bytes,false);
            using var reader = XmlReader.Create(stream, new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = Limit
            });
            var root = XElement.Load(reader);
            XNamespace ns = root.Name.Namespace;
            string? Text(XElement? parent, string name) =>
                parent?.Element(ns + name) is { HasElements: false } element ? element.Value.Trim() : null;
            uint? Number(XElement? parent, string name) =>
                uint.TryParse(Text(parent,name), NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : null;

            if (root.Name.LocalName != "Device" || root.Element(ns + "Model") is not { } model)
                throw new DeviceDataException("Malformed device model.");
            var updates = new List<UpdateFile>();
            foreach (var file in root.Elements(ns + "MassStorageMode").Elements(ns + "UpdateFile"))
            {
                if (!string.Equals(Text(file,"Path"),"Garmin/ExtData",StringComparison.OrdinalIgnoreCase)
                    || Text(file,"FileName") is not { } name || !FontNames.IsResource(name)) continue;
                var v = file.Element(ns + "Version");
                string? version = Number(v,"Major") is uint major && Number(v,"Minor") is uint minor
                    ? FormattableString.Invariant($"{major}.{minor:D2}") : null;
                var declared = Text(file, "PartNumber");
                string? part = FontNames.Part(name);
                string? declaredPart = part != null && declared is { Length: 7 or 12 }
                    ? FontNames.Part(declared + ".tmp") : null;
                updates.Add(new(declaredPart ?? part, name, version));
            }
            var description = Description(model.Element(ns + "Description"));
            var modelPart = Text(model,"PartNumber");
            return new DeviceModel(modelPart != null && ModelPart().IsMatch(modelPart) ? modelPart : null,
                description, Number(model,"SoftwareVersion") is uint n ? FontNames.Version(n) : null, updates);
        }
        catch (Exception ex) when (ex is XmlException or ArgumentException or InvalidOperationException)
        {
            // XML diagnostics can include data and paths supplied by the device.
            throw new DeviceDataException("Malformed device XML.");
        }
    }
}
