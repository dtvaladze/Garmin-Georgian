using System.Globalization;

namespace GarminInspect.Core;

public record Request(string Command, InspectOptions Options, string Directory);

public static class Cli
{
    public const string Busy = "Watch busy or access denied. Close Garmin Express and Explorer windows showing the watch.";
    public const string Copyright = "The exported fonts are Garmin's copyrighted files. For local backup only. Do not share them.";
    public const string Help = """
        garmin-inspect --help
        garmin-inspect devices
        garmin-inspect inspect [--out DIR] [--export-fonts] [--no-hash] [--max-probe N]

        devices       Count Garmin WPD devices and show USB product IDs without opening a session.
        inspect       Read font metadata and write report.json and report.md.
        --out         Use a new or empty directory. Default is work/inspect/yyyyMMdd-HHmmss (UTC).
        --export-fonts
                      Back up readable fonts and SHA256SUMS locally. Do not share Garmin's copyrighted files.
        --no-hash     Omit report hashes. Exports still require checksums.
        --max-probe   Limit object lookups in each of up to two probes (default 8192, 0 disables probing).

        Exit codes
        0 success, 1 usage, 2 no device, 3 multiple devices, 4 busy or denied, 5 error, 6 partial.
        A partial inspection means GarminDevice.xml or ExtData was not found, a declared font was not visible,
        or the inspector found an empty font, a read failure, or a size mismatch.
        """;

    public static int Run(string[] args, DateTimeOffset now, Func<IReadOnlyList<string>> enumerate,
        Func<string, IReadOnlyMtpSource> open, TextWriter output, TextWriter errors)
    {
        var request = Parse(args, now);
        if (request == null || request.Command == "--help")
        {
            output.WriteLine(Help);
            return request == null ? 1 : 0;
        }

        try
        {
            var ids = enumerate().Where(Mtp.IsGarmin).ToArray();
            int selection = ids.Length switch { 0 => 2, 1 => 0, _ => 3 };
            if (request.Command == "devices")
            {
                output.WriteLine($"Garmin devices found {ids.Length}");
                foreach (var id in ids) output.WriteLine($"USB product ID {Mtp.ProductId(id) ?? "unknown"}");
                return selection;
            }
            if (selection != 0)
            {
                errors.WriteLine(ids.Length == 0 ? "No Garmin WPD device found." : "Connect only one Garmin watch.");
                return selection;
            }

            if (request.Options.ExportFonts) output.WriteLine(Copyright);
            using var source = open(ids[0]);
            var report = Inspector.Run(source, now, request.Options, request.Directory);
            output.WriteLine(report.Summary());
            return report.ExitCode;
        }
        catch (Exception e)
        {
            var error = Error(e);
            errors.WriteLine(error.Message);
            return error.Code;
        }
    }

    public static Request? Parse(string[] args, DateTimeOffset now)
    {
        if (args is ["devices" or "--help"]) return new(args[0],new(),"");
        if (args.Length == 0 || args[0] != "inspect") return null;
        string directory = Path.Combine("work","inspect",now.UtcDateTime.ToString("yyyyMMdd-HHmmss",CultureInfo.InvariantCulture));
        var options = new InspectOptions();
        var seen = new HashSet<string>();
        for (int i = 1; i < args.Length; i++)
        {
            if (!seen.Add(args[i])) return null;
            switch (args[i])
            {
                case "--out" when ++i < args.Length && !string.IsNullOrWhiteSpace(args[i]) &&
                    !args[i].StartsWith("--",StringComparison.Ordinal):
                    directory = args[i];
                    break;
                case "--export-fonts":
                    options = options with { ExportFonts = true };
                    break;
                case "--no-hash":
                    options = options with { Hash = false };
                    break;
                case "--max-probe" when ++i < args.Length &&
                    int.TryParse(args[i],NumberStyles.None,CultureInfo.InvariantCulture,out int limit):
                    options = options with { MaxProbe = limit };
                    break;
                default: return null;
            }
        }
        return new("inspect",options,directory);
    }

    public static (int Code, string Message) Error(Exception ex)
    {
        // Windows' own error number: no device data, and the only clue to a failed WPD call.
        string code = $" (0x{ex.HResult:X8})";
        return Mtp.Classify(ex) switch
        {
            Failure.Denied or Failure.Busy => (4, Busy + code),
            Failure.Disconnected => (2, "Watch disconnected or not responding. Unplug and reconnect it." + code),
            _ when ex is DeviceDataException data => (5, "Invalid or ambiguous device data. " + ex.Message +
                (data.WindowsError is int error ? $" (0x{error:X8})" : "")),
            _ when ex is InvalidDataException => (5, "Invalid or ambiguous device data."),
            _ when ex is IOException => (5, "I/O error. Use a new or empty writable output directory." + code),
            _ => (5, "Read-only inspection failed." + code)
        };
    }
}
