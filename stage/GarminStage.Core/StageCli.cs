using GarminInspect.Core;

namespace GarminStage.Core;

public static class StageCli
{
    private static string Usage(IReadOnlyList<StageTarget> targets) => $"""
        garmin-stage install --part PART --file PATH [--approve CODE]
        garmin-stage restore --part PART --file PATH [--allow-unexpected] [--approve CODE]
        garmin-stage discard --part PART [--file PATH] [--approve CODE]
        PART must be {string.Join(" or ",targets.Select(t => t.Part))}.
        For a partial copy, supply the complete original or build with --file.
        Omit --approve for a read-only check.
        """;

    private sealed record Request(StageStep Step, string Part, string? File, bool AllowUnexpected, string? Approval);

    private static Request? Parse(string[] args)
    {
        if (args.Length == 0) return null;
        StageStep? step = args[0] switch
        {
            "install" => StageStep.Install,
            "restore" => StageStep.Restore,
            "discard" => StageStep.Discard,
            _ => null
        };
        if (step == null) return null;
        string? part = null, file = null, approval = null;
        bool allow = false;
        for (int i = 1; i < args.Length; i++)
        {
            if (args[i] == "--allow-unexpected" && step == StageStep.Restore && !allow)
            {
                allow = true;
                continue;
            }
            string option = args[i];
            if (++i == args.Length || string.IsNullOrWhiteSpace(args[i]) ||
                args[i].StartsWith("--",StringComparison.Ordinal)) return null;
            switch (option)
            {
                case "--part" when part == null: part = args[i]; break;
                case "--file" when file == null: file = args[i]; break;
                case "--approve" when approval == null: approval = args[i]; break;
                default: return null;
            }
        }
        if (part == null || step != StageStep.Discard && file == null) return null;
        return new(step.Value,part,file,allow,approval);
    }

    private static string Approval(StageStep step, StageTarget target) => step == StageStep.Discard
        ? "discard-" + target.Part
        : $"{step.ToString().ToLowerInvariant()}-{target.Part}-{target.Hash(step)[..12]}";

    private static byte[] ReadFile(string path, StageTarget target, StageStep step, Func<string,Stream> open)
    {
        long size = step == StageStep.Discard ? target.OriginalBytes : target.Size(step);
        long other = step == StageStep.Discard ? target.BuildBytes : size;
        if (size is <= 0 or > FontStream.Limit || other is <= 0 or > FontStream.Limit) throw new InvalidDataException();
        using var stream = open(path);
        byte[] bytes = new byte[Math.Max(size,other)];
        int read = stream.ReadAtLeast(bytes,bytes.Length,throwOnEndOfStream:false);
        if (read != size && read != other || stream.ReadByte() != -1) throw new InvalidDataException();
        return read == bytes.Length ? bytes : bytes[..read];
    }

    public static int Run(string[] args, Func<IReadOnlyList<string>> enumerate,
        Func<string,IReadOnlyMtpSource> openRead, Func<string,StageTarget,IStagingWatch> openWrite,
        TextWriter output, TextWriter errors, IReadOnlyList<StageTarget>? targets = null, Func<string,Stream>? openFile = null)
    {
        targets ??= StageTarget.Approved;
        var request = Parse(args);
        if (request == null || targets.Where(t => t.Part == request.Part).ToArray() is not [var target])
        {
            errors.WriteLine(Usage(targets));
            return 1;
        }
        string code = Approval(request.Step,target);
        if (request.Approval != null && request.Approval != code)
        {
            errors.WriteLine("Incorrect approval code.");
            return 1;
        }

        var stager = new Stager(target,targets);
        byte[] data = [];
        StageContext? context = null;
        try
        {
            if (request.File != null)
            {
                var local = ReadFile(request.File,target,request.Step,openFile ?? File.OpenRead);
                if (request.Step == StageStep.Discard)
                {
                    WaitingRules.RequireKnown(target,local);
                    context = new([],KnownFiles:[local]);
                }
                else data = local;
            }
            stager.RequireLocal(request.Step,data,request.AllowUnexpected);
        }
        catch (Exception)
        {
            errors.WriteLine("Could not verify the local file size and SHA-256.");
            return 2;
        }

        string? Select() => enumerate().Where(Mtp.IsGarmin).Take(2).ToArray() is [var id] ? id : null;
        StageResult result;
        try
        {
            if (Select() is not string id)
            {
                errors.WriteLine("Connect exactly one Garmin watch.");
                return 2;
            }
            if (request.Approval == null)
            {
                StageCheck check;
                using (var source = openRead(id))
                    check = stager.Check(source,request.Step,data,request.AllowUnexpected,context);
                if (!check.Passed)
                {
                    errors.WriteLine(check.Message);
                    return 2;
                }
                output.WriteLine(check.Message);
                string action = request.Step == StageStep.Discard ? "delete" : "create";
                output.WriteLine($"Would {action} GARMIN/ExtData/{target.WaitingName}.");
                output.WriteLine($"To approve, repeat with --approve {code}");
                return 0;
            }

            IStagingWatch OpenWriter()
            {
                if (Select() != id) throw new DeviceDataException("Device selection changed.");
                return openWrite(id,target);
            }
            result = stager.Run(request.Step,() => openRead(id),OpenWriter,data,request.AllowUnexpected,context);
        }
        catch (Exception e)
        {
            errors.WriteLine(Stager.Error(e));
            return 2;
        }
        if (result.Outcome is StageOutcome.StagedVerified or StageOutcome.Discarded)
        {
            output.WriteLine(result.Message);
            return 0;
        }
        errors.WriteLine(result.Message);
        return result.Outcome == StageOutcome.Unverified ? 3 : 2;
    }
}
