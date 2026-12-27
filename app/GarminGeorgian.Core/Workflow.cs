using System.Security.Cryptography;
using System.Text;
using GarminInspect.Core;
using GarminStage.Core;

namespace GarminGeorgian.Core;

// Values may be text IDs, for names of fonts. First is a sentence before the main one.
public sealed record Message(TextId Id, params object[] Values)
{
    public TextId? First { get; init; }
    public bool DoNotUnplug { get; init; }
}

// One action at a time, on one thread. What the user is told is decided here and nowhere else.
public sealed class Workflow
{
    private sealed class Stop(TextId reason) : Exception
    {
        public TextId Reason => reason;
    }

    private readonly IWatchAccess watch;
    private readonly IReadOnlyList<StageTarget> targets;
    private readonly TimeProvider time;
    private readonly int fontsPerRestart;
    private readonly BackupStore store;
    private readonly WriteLog log;
    private string? device;          // Windows' path of the watch that was read. Never shown, logged or stored.
    private Exception? deviceError, surveyError;
    private HashSet<string> suspects = [];   // Fonts that were seen with a broken copy. Until a reading shows it whole or gone.
    private long lastAnswer;

    public Workflow(IWatchAccess watch, AppPaths paths, IReadOnlyList<StageTarget> targets, TimeProvider time, int fontsPerRestart = Rules.FontsPerRestart)
    {
        (this.watch,this.targets,this.time,this.fontsPerRestart) = (watch,targets,time,fontsPerRestart);
        store = new(paths,targets);
        log = new(paths.LogFile,targets.Select(t => t.Part).ToArray());
        Answered();
        State = new(null,store.List(),Originals(),log.Unfinished());
        Status = State.Unfinished.Count > 0 ? new(TextId.ReconnectAndRead) { DoNotUnplug = true } : new(TextId.Welcome);
    }

    public AppState State { get; private set; }
    public Message Status { get; private set; }
    public string Details { get; private set; } = "";
    public event Action? Changed;
    // Moves whenever the watch answers, also in the middle of a long read.
    public DateTimeOffset LastAnswer => new(Volatile.Read(ref lastAnswer),TimeSpan.Zero);
    public Availability For(AppAction action) => Rules.For(action,State,fontsPerRestart);

    private void Answered() => Volatile.Write(ref lastAnswer,time.GetUtcNow().Ticks);
    private IReadOnlySet<string> Originals() => targets.Where(t => store.Original(t) != null).Select(t => t.Part).ToHashSet();
    private bool Broken => State.Reading is { } reading ? reading.Fonts.Any(f => f.Broken) : suspects.Count > 0;
    private AppState WithDisk() => State with { Backups = store.List(), OriginalsOnDisk = Originals() };

    private void Say(Message message)
    {
        Status = message;
        Changed?.Invoke();
    }

    private void Busy(TextId id, params object[] values)
    {
        Answered();   // The silence of the watch counts from here.
        Say(new(id,values) { DoNotUnplug = true });
    }

    public static TextId Name(StageTarget target) => target.Part switch
    {
        "006-D8945-50" => TextId.TitleFont, "006-D8945-13" => TextId.TextFont, "006-D8945-46" => TextId.SenderFont, _ => TextId.Unknown
    };

    // The connection

    private string Select()
    {
        IReadOnlyList<string> ids;
        try { ids = watch.DeviceIds(); }
        catch (Exception e)
        {
            deviceError = e;
            throw;
        }
        return ids switch { [] => throw new Stop(TextId.NoWatch), [var id] => id, _ => throw new Stop(TextId.SeveralWatches) };
    }

    private string SameWatch()
    {
        string? id;
        try { id = Select(); }
        catch (Stop) { id = null; }
        return id != null && id == device ? id : throw new Stop(TextId.ReadAgain);
    }

    private T Open<T>(Func<T> open)
    {
        try
        {
            var source = open();
            Answered();
            return source;
        }
        catch (Exception e)
        {
            deviceError = e;
            throw;
        }
    }

    private WatchedSource OpenRead(string id) => new(Open(() => watch.OpenRead(id)),Answered,e => deviceError = e);
    private WatchedStaging OpenWrite(string id, StageTarget target) => new(Open(() => watch.OpenWrite(id,target)),Answered,e => deviceError = e);

    private TextId Explain(Exception e)
    {
        if (e is Stop stop) return stop.Reason;
        bool fromWatch = ReferenceEquals(e,deviceError) || ReferenceEquals(e,surveyError);
        var cause = fromWatch ? deviceError ?? e : e;   // A survey reports its own error. The first one says more.
        // Type and number only. A message could hold a path or something the watch sent.
        Note($"{(fromWatch ? "Watch" : "PC")}: {cause.GetType().Name} 0x{((cause as DeviceDataException)?.WindowsError ?? cause.HResult):X8}");
        if (e is DeviceDataException or InvalidDataException) return TextId.CannotReadWatch;
        if (!fromWatch) return AppPaths.IsFileError(e) ? TextId.DiskProblem : TextId.UnexpectedError;
        return Mtp.Classify(e) switch
        {
            Failure.Busy or Failure.Denied => TextId.WatchBusy,
            Failure.Disconnected => TextId.Disconnected,
            _ => TextId.CannotReadWatch
        };
    }

    private void Note(string line) => Details += line + Environment.NewLine;

    // Reading

    private void Look(string id)
    {
        StageSurvey survey;
        deviceError = null;
        using (var source = OpenRead(id))
        {
            try { survey = StageSurvey.Read(source,targets); }
            catch (Exception e)
            {
                surveyError = e;
                throw;
            }
        }
        // The writing code needs the version. Without it every write would be refused at the last moment.
        if (survey.ModelPart == null || survey is { RightModel: true, Software: null }) throw new Stop(TextId.CannotReadWatch);
        var (interrupted,open) = log.Read();
        var reading = WatchReading.From(survey,interrupted,open.Union(suspects).ToHashSet());
        // Whatever an interrupted copy left is gone or whole.
        foreach (var font in reading.Fonts.Where(f => f.Waiting is WaitingState.None or WaitingState.Original or WaitingState.Georgian))
            if (open.Contains(font.Target.Part)) log.Cleared(time.GetUtcNow(),font.Target.Part);
        foreach (var font in reading.Fonts.Where(f => f.Broken && !open.Contains(f.Target.Part))) log.Broken(time.GetUtcNow(),font.Target.Part);
        if (reading.RightModel) suspects = reading.Fonts.Where(f => f.Broken).Select(f => f.Target.Part).ToHashSet();
        device = id;
        State = State with { Reading = reading, Unfinished = log.Unfinished() };
        Describe(survey,reading);
    }

    private void Describe(StageSurvey survey, WatchReading reading)
    {
        Note($"{time.GetUtcNow():yyyy-MM-dd HH:mm} UTC, app {typeof(Workflow).Assembly.GetName().Version!.ToString(3)}");
        Note($"Model {survey.ModelPart ?? "unknown"}, software {survey.Software ?? "unknown"}, {survey.FontCount} fonts, free bytes {survey.FreeBytes?.ToString() ?? "unknown"}");
        foreach (var (part,font) in survey.Parts.Zip(reading.Fonts))
        {
            Note($"{part.Target.Part}: {font.State}, waiting: {font.Waiting}");
            foreach (var file in part.Imported.Concat(part.Waiting))
                Note(file.Content == null ? "  unreadable" : $"  {file.Content.Length} bytes, SHA-256 {Convert.ToHexStringLower(SHA256.HashData(file.Content))}");
        }
        if (survey.OtherWaiting > 0) Note($"Waiting files of other fonts: {survey.OtherWaiting}");
    }

    private void Forget()
    {
        device = null;
        State = State with { Reading = null };
    }

    // What to do next, from what is on the watch.
    private Message Next()
    {
        var reading = State.Reading!;
        if (Broken)
            return new(reading.Fonts.Where(f => f.Broken).All(f => f.WaitingRemovable) ? TextId.RemoveThenLook : TextId.KeepChargingAndAsk) { DoNotUnplug = true };
        return For(AppAction.Write).Reason switch
        {
            null => new(TextId.Ready,reading.Fonts.Count(f => f.State == FontState.Original)),
            TextId.AllGeorgian => new(TextId.Finished),
            var reason => new(reason.Value)
        };
    }

    public void Read()
    {
        Details = "";
        Busy(TextId.Reading);
        try
        {
            Look(Select());
            Say(Next());
        }
        catch (Exception e) { Fail(e); }
    }

    // A broken copy on the watch matters more than any other answer.
    private void Report(TextId id)
    {
        if (State.Reading != null) Say(Broken ? Next() with { First = id } : new(id));
        else Say(Broken || State.Unfinished.Count > 0 ? new(TextId.ReconnectAndRead) { First = id, DoNotUnplug = true } : new(id));
    }

    // Only for failures before anything was sent.
    private void Fail(Exception e)
    {
        var reason = Explain(e);
        Forget();
        Report(reason);
    }

    // For an error that no action handled. Whether something was sent is not known, so the careful answer is the only true one.
    public void BrokeOff(Exception e)
    {
        Explain(e);
        Forget();
        State = State with { Unfinished = log.Unfinished() };
        Say(new(TextId.ReconnectAndRead) { DoNotUnplug = true });
    }

    public void BackUp()
    {
        Require(AppAction.BackUp);
        Details = "";
        Busy(TextId.BackingUp);
        try
        {
            BackupInfo backup;
            using (var source = OpenRead(SameWatch())) backup = store.Create(source,time.GetLocalNow());
            State = WithDisk();
            if (!backup.Complete) Forget();   // The watch changed or did not answer, so the last reading may no longer be true.
            Details = File.ReadAllText(Path.Combine(backup.Folder,"report.md"));
            Report(backup.Complete ? TextId.BackupDone : TextId.BackupIncomplete);
        }
        catch (Exception e)
        {
            // A full disk says nothing about the watch, so what was read stays valid.
            if (Explain(e) is var reason && reason != TextId.DiskProblem) Forget();
            Report(reason);
        }
    }

    // Writing

    private void Require(AppAction action)
    {
        if (!For(action).Enabled) throw new InvalidOperationException();
    }

    public void Write(bool acceptOtherSoftware) => Copy(AppAction.Write,StageStep.Install,acceptOtherSoftware);
    public void Restore(bool acceptOtherSoftware) => Copy(AppAction.Restore,StageStep.Restore,acceptOtherSoftware);

    private StageItem[] Items(AppAction action)
    {
        var next = Rules.Next(action,State.Reading!,fontsPerRestart);
        // Read from disk now, with its hash checked again, not remembered from earlier.
        State = WithDisk();
        if (For(action).Reason is { } reason) throw new Stop(reason);
        return next.Select(t =>
        {
            byte[] original = store.Original(t) ?? throw new Stop(TextId.BackUpFirst);
            return new StageItem(t,action == AppAction.Write ? FontBuilder.Build(t,original) : original);
        }).ToArray();
    }

    private void Copy(AppAction action, StageStep step, bool acceptOtherSoftware)
    {
        Require(action);
        var reading = State.Reading!;
        if (!reading.KnownSoftware && !acceptOtherSoftware) throw new InvalidOperationException();
        Details = "";
        Busy(TextId.Checking);
        StageItem[] items;
        try
        {
            SameWatch();
            items = Items(action);
        }
        catch (Stop stop) when (stop.Reason == TextId.BackUpFirst)
        {
            Say(new(stop.Reason));
            return;
        }
        catch (Exception e)
        {
            Fail(e);
            return;
        }

        TextId? stopped = null;
        int number = 0;
        BatchResult result;
        try
        {
            result = new StageBatch(targets,allowOtherSoftware: !reading.KnownSoftware).Run(step,items,
                () => OpenRead(SameWatch()),target => OpenWrite(SameWatch(),target),
                target =>
                {
                    // The way back must still be there before each copy, not only before the first.
                    State = WithDisk();
                    stopped = For(action).Reason == TextId.BackUpFirst ? TextId.BackUpFirst : null;
                    if (stopped is { } reason) throw new Stop(reason);
                    stopped = TextId.CannotLog;
                    log.Starting(time.GetUtcNow(),step,target.Part,step == StageStep.Install ? target.BuildSha256 : target.OriginalSha256);
                    stopped = null;
                    Busy(TextId.Copying,Name(target),++number,items.Length);
                },
                (target,one) => log.Finished(time.GetUtcNow(),step,target.Part,one.Outcome,one.Reach));
        }
        // The batch reports failures as results. If it throws all the same, assume the worst.
        catch (Exception e) { result = new(StageOutcome.Unverified,StageReach.Started,null,[],e.GetType().Name); }
        Note(result.Message);

        bool verified = result.Outcome == StageOutcome.StagedVerified;
        if (!verified && result.Reach == StageReach.NothingSent && result.Staged.Count == 0)
        {
            if (stopped != TextId.BackUpFirst) Forget();
            State = State with { Unfinished = log.Unfinished() };
            Say(new(stopped ?? TextId.ReadAgain));
            return;
        }

        int left = reading.Fonts.Count(f => f.State == (action == AppAction.Write ? FontState.Original : FontState.Georgian)) - items.Length;
        var copied = action == AppAction.Write ? WaitingState.Georgian : WaitingState.Original;
        // Only what this last look shows may lead to "restart the watch".
        LookAgain(verified ? null : TextId.NotAllCopied,() =>
            !verified || items.Any(i => State.Reading!.Fonts.Single(f => f.Target == i.Target).Waiting != copied)
                ? new(TextId.SafeToUnplug) { First = TextId.NotAllCopied }
                : left > 0 ? new(TextId.RestartThenAgain,left) : new(TextId.RestartNow));
    }

    public void RemoveWaiting()
    {
        Require(AppAction.RemoveWaiting);
        Details = "";
        Busy(TextId.Removing);
        State = WithDisk();
        if (For(AppAction.RemoveWaiting).Reason is { } reason)
        {
            Report(reason);
            return;
        }
        var fonts = Rules.Next(AppAction.RemoveWaiting,State.Reading!).Select(t => State.Reading!.Fonts.Single(f => f.Target == t)).ToArray();
        int removed = 0;
        Func<Message> notRemoved = () => new(TextId.SafeToUnplug) { First = TextId.NotRemoved };
        foreach (var font in fonts)
        {
            string part = font.Target.Part;
            if (font.Waiting == WaitingState.Original && store.Original(font.Target) == null)
            {
                LookAgain(TextId.NotRemoved,notRemoved);
                return;
            }
            try { log.Starting(time.GetUtcNow(),StageStep.Discard,part,null); }
            catch (Exception e) when (AppPaths.IsFileError(e))
            {
                if (removed == 0) Report(TextId.CannotLog);
                else LookAgain(TextId.NotRemoved,notRemoved);
                return;
            }
            // Removing half a copy is always right, so it does not ask about the software version.
            var result = new Stager(font.Target,targets,allowOtherSoftware: true).Run(StageStep.Discard,() => OpenRead(SameWatch()),
                () => OpenWrite(SameWatch(),font.Target),context: new([],KnownFiles: font.KnownFiles,Interrupted: log.Read().Interrupted.Contains(part)));
            log.Finished(time.GetUtcNow(),StageStep.Discard,part,result.Outcome,result.Reach);
            Note(result.Message);
            if (result.Outcome == StageOutcome.Discarded)
            {
                removed++;
                continue;
            }
            LookAgain(TextId.NotRemoved,notRemoved,removalFailed: true);
            return;
        }
        LookAgain(null,() => State.Reading!.Fonts.Any(f => f.Waiting != WaitingState.None) ? Next() with { First = TextId.Removed } : new(TextId.Removed));
    }

    // After a write or removal: one more reading, then exactly one answer.
    private void LookAgain(TextId? first, Func<Message> safe, bool removalFailed = false)
    {
        Busy(TextId.Checking);
        State = State with { Unfinished = log.Unfinished() };
        try
        {
            Look(SameWatch());
            // It was the right model a moment ago. An answer without the three fonts shows nothing.
            if (!State.Reading!.RightModel) throw new Stop(TextId.CannotReadWatch);
        }
        catch (Exception e)
        {
            Explain(e);
            Forget();
            Say(new(TextId.ReconnectAndRead) { First = first, DoNotUnplug = true });
            return;
        }
        if (Broken) Say((removalFailed ? new(TextId.KeepChargingAndAsk) { DoNotUnplug = true } : Next()) with { First = first });
        else Say(safe());
    }
}
