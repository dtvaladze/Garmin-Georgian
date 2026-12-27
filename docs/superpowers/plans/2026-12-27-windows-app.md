# Garmin Georgian Windows App Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** One `GarminGeorgian.exe` that reads the watch, backs up its fonts, writes the three Georgian fonts and restores the originals.

**Architecture:** `stage/` learns to copy several approved fonts before one restart and to say how far a copy got. `app/GarminGeorgian.Core` holds
everything that can be tested without a window: font code, backups, log, states, button rules, workflow, texts. `app/GarminGeorgian` is a thin WPF window.

**Tech Stack:** C# / .NET 10 (`global.json`: 10.0.405), WPF, CsWin32 0.3.382, xUnit 2.9.3, Python 3.13 tools with the pinned `tools/requirements.txt`.

**Spec:** `docs/superpowers/specs/2026-12-27-windows-app-design.md`

## Global Constraints

- The app can write only six files: original and Georgian version of `006-D8945-50`, `-13`, `-46`, by SHA-256 and size (`StageTarget.Approved`).
- Model `006-B4587-00` only. Software other than 16.12 needs the app's extra tick; `garmin-stage` keeps refusing it.
- Never overwrite, never delete a loaded font, never retry alone. Nothing under `src/` changes.
- Garmin's fonts never enter the repository, the `.exe` or a test. Tests use synthetic fonts. `.bin`, `.fnt` and `.tmp` are git-ignored: name data files `.dat`.
- No serial number, unit ID, device path or notification content in any message, report, log or exception text. Exceptions reach the user only as fixed texts.
- No network, no telemetry. New NuGet packages: none.
- Files go to `%LOCALAPPDATA%\GarminGeorgian\` (`Backups`, `Logs`, `settings.json`), never to Documents.
- Every user-visible text exists in Georgian and English.
- **No agent runs the app, `garmin-stage` or `garmin-inspect` against a watch.** Task 11 needs the owner's approval for each write.
- **No commits, no pushes:** the owner declined both on 2026-12-27. Each task ends with a *checkpoint*: a tree object made with a temporary index
  (`GIT_INDEX_FILE=<scratchpad>/index git add -A && GIT_INDEX_FILE=<scratchpad>/index git write-tree`), so that `git diff <tree> <tree>` shows one task.
- Code style as in `stage/`: file-scoped namespaces, primary constructors, no space after commas in argument lists, comments only for reasons.
- Build and test: `dotnet build -warnaserror` and `dotnet test`, both clean after every task.

## Review Focus

1. **The watch is swapped or unplugged between reading and writing:** the write is refused, nothing is sent, the old reading is dropped. (Task 6)
2. **The app is killed or the PC loses power in the middle of a copy:** the next start says "Do not restart the watch" before anything else. (Tasks 4, 6)
3. **The Windows user name has Georgian letters or spaces:** backups, log and settings work. (Task 4)
4. **Windows runs with Georgian regional settings (`ka-GE`: decimal comma, other dates):** versions, hashes, JSON and folder names stay the same. (Tasks 4, 7)
5. **The app is started twice:** the second one brings the first to the front and exits, so two copies can never run together. (Task 8)

## Files

| File | Responsibility |
|---|---|
| `stage/GarminStage.Core/StageTarget.cs` | Three approved targets, results, `StagedFile`, `StageContext` |
| `stage/GarminStage.Core/StageSurvey.cs` (new) | What is on the watch: model, the three fonts, all waiting files |
| `stage/GarminStage.Core/WaitingRules.cs` (new) | Whose waiting file is it |
| `stage/GarminStage.Core/Stager.cs`, `StageDiscovery.cs`, `StageCli.cs` | One change, with the stricter checks |
| `stage/GarminStage.Core/StageBatch.cs` (new) | Several fonts before one restart |
| `stage/GarminStage/StagingWatch.cs` (new) | Public way for the app to open the writing connection |
| `app/GarminGeorgian.Core/*.cs` (new) | One class per file as named in Tasks 3 to 7 |
| `app/GarminGeorgian/` (new) | WPF window and Windows plumbing |
| `tools/export_letters.py`, `tools/test_export_letters.py` (new) | Letter file and synthetic fixtures from Noto |
| `tests/GarminGeorgian.Tests/` (new, `net10.0-windows`, `UseWPF`) | Tests for both app projects |

Order: 1 → 2 and 3 → 4 in parallel, then 5 → 6 → 7, with 8 in parallel from 6 on, then 9, 10, 11.

---

### Task 1: Several fonts before one restart

**Files:** Modify `StageTarget.cs`, `Stager.cs`, `StageDiscovery.cs`; create `StageBatch.cs`; modify `tests/GarminStage.Tests/{FakeWatch,StagerTests,StageCliTests}.cs`; create `tests/GarminStage.Tests/StageBatchTests.cs`

**Interfaces — Produces** (namespace `GarminStage.Core`):

```csharp
public enum StageReach { NothingSent, Started, Committed }   // Started: Create was called and did not return.
public sealed record StagedFile(string Part, uint Handle, string Name, long Size, string Sha256);
public record StageResult(StageOutcome Outcome, string Message, StageReach Reach = StageReach.NothingSent, StagedFile? Staged = null);
public sealed record StageContext(IReadOnlyList<StagedFile> Earlier, long BytesToFollow = 0);
public sealed class Stager(StageTarget target, IReadOnlyList<StageTarget>? targets = null, bool allowOtherSoftware = false)
//  Run(..., bool allowUnexpected = false, StageContext? context = null)
public sealed record StageItem(StageTarget Target, ReadOnlyMemory<byte> Data);
public sealed record BatchResult(StageOutcome Outcome, StageReach Reach, StageTarget? At, IReadOnlyList<StagedFile> Staged, string Message);
public sealed class StageBatch(IReadOnlyList<StageTarget>? targets = null, bool allowOtherSoftware = false)
{
    public BatchResult Run(StageStep step, IReadOnlyList<StageItem> items, Func<IReadOnlyMtpSource> openRead, Func<StageTarget,IStagingWatch> openWrite,
        Action<StageTarget>? before = null, Action<StageTarget,StageResult>? after = null);
}
```

Decisions:
- `StageTarget.Approved` loses `-64` and keeps the order `-50`, `-13`, `-46`.
- `StageLayout.OtherWaiting` (bool) becomes `AllWaiting` (`FoundFont[]`, every `.tmp` in `ExtData`). For Install and Restore, `AllWaiting` must equal
  `context.Earlier` exactly: same handle, name, size, and the hash read again. Anything else refuses.
- Before Install and Restore every *other* target must have exactly one imported `<part>.fnt` with a known hash. Skipped only with `allowUnexpected`.
- Free space must cover the file, `BytesToFollow` and 16 MiB.
- A batch opens a new reading and a new writing session per font, stops at the first result that is not `StagedVerified`, and ends with one more reading
  session that confirms every staged file and all imported fonts. A difference there is `Unverified`, `Committed`, `At = null`.
- `before` throwing means that font is not sent: `NotWritten`, `NothingSent`.
- `Discard` is rejected by `StageBatch`. Items need distinct parts, all from `targets`.

- [ ] **Step 1: Extend `FakeWatch`.** `Create` gives each new `.tmp` the next free handle from 5 (unless `Returned` is set), `Restart()` imports every waiting file, the
  second target's original is imported at handle 8, and the foreign `D999999.tmp` is no longer there by default. Add a constructor
  `FakeWatch(IReadOnlyList<(StageTarget Target,byte[] Imported)> fonts)` for Task 5. Existing tests keep their meaning.
- [ ] **Step 2: Write the failing tests** in `StageBatchTests.cs`:

```csharp
[Fact] public void TwoFontsThenOneRestart()
{   // both waiting, verified, then both imported
    var result = Batch.Run(StageStep.Install,Both,watch.OpenRead,_ => watch.OpenWrite());
    Assert.Equal((StageOutcome.StagedVerified,2),(result.Outcome,result.Staged.Count));
    watch.Restart();
    Assert.Equal([FakeWatch.Build,FakeWatch.SecondBuild],watch.ImportedContents());
}
[Theory] [InlineData("handle")] [InlineData("name")] [InlineData("size")] [InlineData("content")] [InlineData("gone")] [InlineData("extra")]
public void EarlierCopyMustBeUntouched(string change)      // NotWritten, NothingSent, At = second, watch.Creates == 1
[Fact] public void FailureAtTheSecondKeepsTheFirst()       // Create throws: Unverified, Started, At = second, Staged = [first]
[Fact] public void CommittedButDifferentIsUnverified()     // read-back differs: Unverified, Committed
[Fact] public void FinalLookCatchesALateChange()           // change after the last copy: Unverified, Committed, At == null
[Fact] public void SpaceForAllIsCheckedBeforeTheFirst()    // Creates == 0
[Fact] public void UnknownOtherFontStopsEverything()       // Creates == 0
[Fact] public void LogFailureMeansNothingIsSent()          // before throws: NotWritten, Creates == 0
[Fact] public void OtherSoftwareOnlyWhenAllowed()          // 17.05: refused by default, StagedVerified with allowOtherSoftware; other model refused in both
```

  In `StagerTests.cs`: `ForeignWaitingFileBlocksInstallAndRestore` (`D999999.tmp`), and `ApprovedTargetsMatchExactlyInOrder` with three targets. In
  `StageCliTests.cs`: 17.05 is refused, and `--part 006-D8945-64` is a usage error.
- [ ] **Step 3:** `dotnet test tests/GarminStage.Tests` → the new tests fail to compile or fail.
- [ ] **Step 4: Implement** as decided above. `Stager.Run` sets `Started` right before `Create` and `Committed` when it returns.
- [ ] **Step 5:** `dotnet build -warnaserror` → 0 warnings; `dotnet test` → all pass. The source checks in `SafetyTests.cs` stay unchanged and pass.
- [ ] **Step 6: Checkpoint.**

### Task 2: Look at the watch, remove only what is ours

**Files:** Create `StageSurvey.cs`, `WaitingRules.cs`, `stage/GarminStage/StagingWatch.cs`; modify `Stager.cs`, `StageCli.cs`, `StageTarget.cs`; tests `StageSurveyTests.cs`, `WaitingRulesTests.cs`, changes in `StagerTests.cs`, `StageCliTests.cs`, `SafetyTests.cs`

**Interfaces — Consumes:** Task 1. **Produces:**

```csharp
public enum WaitingKind { Original, Georgian, Incomplete, Foreign }
public static class WaitingRules
{   // known: complete files of this target; anything else in it throws ArgumentException. content null: unreadable.
    public static WaitingKind Classify(StageTarget target, string name, byte[]? content, IReadOnlyList<ReadOnlyMemory<byte>> known, bool interrupted);
}
public sealed record SurveyFile(string Name, byte[]? Content, bool? ReadOnly);
public sealed record SurveyPart(StageTarget Target, IReadOnlyList<SurveyFile> Imported, IReadOnlyList<SurveyFile> Waiting);
public sealed record StageSurvey(string? ModelPart, string? ModelName, string? Software, bool RightModel, int FontCount, long? FreeBytes,
    IReadOnlyList<SurveyPart> Parts, int OtherWaiting)       // OtherWaiting: .tmp files of any other font
{
    public static StageSurvey Read(IReadOnlyMtpSource source, IReadOnlyList<StageTarget>? targets = null);
}
// StageContext gains: IReadOnlyList<ReadOnlyMemory<byte>>? KnownFiles = null, bool Interrupted = false   (used by Discard only)
public static class StagingWatch { public static IStagingWatch Open(string id, StageTarget target); }     // project GarminStage
```

Decisions:
- `Classify`: a name other than `<part>.tmp` is `Foreign`. A full hash match is `Original` or `Georgian`. A **non-empty** true beginning of a known file is
  `Incomplete`. Anything else, including empty or unreadable, is `Incomplete` if `interrupted`, otherwise `Foreign`.
- `Read`: a tolerant `Discovery` gives model and font count for any Garmin. Only for the approved model does it go on with the strict `StageDiscovery` and read
  the approved fonts and their waiting files. An unreadable file has `Content = null`; a lost connection or unfinished transfer throws.
- `Discard` reads the waiting file and refuses `Foreign`, before the protection check that exists today. Other waiting files are left alone.
- `garmin-stage discard` takes an optional `--file PATH`, one of the target's two files, as `KnownFiles`. Without it only a complete copy can be discarded.

- [ ] **Step 1: Failing tests.** `WaitingRulesTests`: one row per decision above, including one byte longer than a known file → `Foreign`. `StageSurveyTests`: other model → `Parts` empty,
  nothing but the manifest read; right model → contents equal the fake's bytes; `D999999.tmp` → `OtherWaiting == 1` and it is never read; disconnect during a read → throws.
  `StagerTests`: `DiscardRefusesForeignContent` (`Deletes == 0`), `DiscardRemovesAKnownBeginning`, `DiscardRemovesAnUnreadableFileOnlyIfInterrupted`.
  `StageCliTests`: `DiscardFileMustBeApproved`. `SafetyTests`: `StagingWatch.cs` contains exactly one `new WpdStagingWatch(id,target)` and nothing else opens it except `Program.cs`.
- [ ] **Step 2:** Run → fail. **Step 3:** Implement. **Step 4:** build and all tests → clean. **Step 5: Checkpoint.**

### Task 3: Georgian letters and font code in C#

**Files:** Create `app/GarminGeorgian.Core/{GarminGeorgian.Core.csproj,BitmapFont.cs,GeorgianLetters.cs,FontBuilder.cs}`, `app/GarminGeorgian.Core/Data/georgian-letters.dat`,
`tools/export_letters.py`, `tools/test_export_letters.py`, `tests/GarminGeorgian.Tests/{GarminGeorgian.Tests.csproj,BitmapFontTests.cs,FontBuilderTests.cs,SyntheticFonts.cs}`,
`tests/GarminGeorgian.Tests/Data/*.dat`; modify `GarminGeorgian.slnx`

**Interfaces — Produces** (namespace `GarminGeorgian.Core`):

```csharp
public sealed class BitmapFontException(string message) : Exception(message);
public sealed record Glyph(int? CodePoint, int Width, ReadOnlyMemory<byte> Rows);
public sealed class BitmapFont
{   // Version, Part, Height, Baseline, Glyphs are public. Same checks as tools/bitmap_font.py.
    public static BitmapFont Parse(byte[] data);  public byte[] Serialize();
    public BitmapFont With(IEnumerable<Glyph> added);  public BitmapFont Without(IReadOnlySet<int> codePoints);
}
public static class GeorgianLetters { public static IReadOnlyList<Glyph> For(string part); public static IReadOnlySet<int> CodePoints { get; } }
public static class FontBuilder   // Both throw BitmapFontException unless input and output have the target's SHA-256 and size.
{ public static byte[] Build(StageTarget target, byte[] original);  public static byte[] Recover(StageTarget target, byte[] georgian); }
// Tests: SyntheticFonts.Targets (parts -50, -13, -46, model 006-B4587-00, software 16.12), .Original(part), .Georgian(part)
```

Letter file, little-endian: `GGL1`, `u16` font count; per font: part (12 ASCII), `u16` height, `u16` baseline, `u16` letter count; per letter: `u32` code point, `u8` width, rows of
`ceil(width/4) × height` bytes. The x-heights come from the recorded builds: `-50` 16, `-13` 20, `-46` 24 px; heights and baselines from `build_georgian.TARGETS`.
Synthetic fonts: same part, version, height and baseline, glyph zero plus `A`–`Z`, `a`–`z`, `가`, with patterns computed from the code point.

- [ ] **Step 1: Python first.** `test_export_letters.py`: the letter file and all six fixtures in the repository equal a fresh export; 67 letters per font; size and descender percent are
  29.25/83, 36.75/76, 44.0/73. Run → fails. Write `export_letters.py` using `build_georgian.letters`, `choose_size` and `bitmap_font.serialize`; run it; tests pass.
- [ ] **Step 2: Failing C# tests.**

```csharp
[Theory] [MemberData(nameof(Parts))] public void SameBytesAsPython(string part) =>
    Assert.Equal(SyntheticFonts.Georgian(part),FontBuilder.Build(SyntheticFonts.Target(part),SyntheticFonts.Original(part)));
[Theory] [MemberData(nameof(Parts))] public void RecoverGivesTheOriginalBack(string part) =>
    Assert.Equal(SyntheticFonts.Original(part),FontBuilder.Recover(SyntheticFonts.Target(part),SyntheticFonts.Georgian(part)));
[Fact] public void AnyChangedByteIsRefused()               // flip one byte at 40 spread positions, both directions: BitmapFontException
[Fact] public void MalformedFontsNeverCrash()              // every truncation and 2,000 seeded mutations: BitmapFontException or an equal round trip
[RealFontFact] [Trait("Category","RealFonts")] public void TheThreeRealFonts()   // Approved targets, build and recover, known hashes
```

  `RealFontFactAttribute` sets `Skip` unless `work/inspect/20261226-163903/fonts` has the three originals. Codex runs tests with `--filter "Category!=RealFonts"`.
- [ ] **Step 3:** Run → fail. **Step 4:** Port `parse`, `serialize`, `add_glyphs` from `tools/bitmap_font.py` with the same limits; use checked arithmetic. **Step 5:** All tests, Python included → pass, the
  real-font test not skipped on this PC. **Step 6: Checkpoint.**

### Task 4: Backups, log, settings

**Files:** Create `app/GarminGeorgian.Core/{AppPaths,BackupStore,WriteLog,Settings}.cs`; tests `BackupStoreTests.cs`, `WriteLogTests.cs`, `SettingsTests.cs`

**Interfaces — Consumes:** `Inspector.Run`, `FontBuilder`, `StageStep/Outcome/Reach`, `SyntheticFonts`. **Produces:**

```csharp
public sealed record AppPaths(string Root) { public string Backups, Logs, LogFile, SettingsFile; public static AppPaths Default { get; } }  // LogFile = Logs\log.jsonl
public sealed record BackupInfo(string Folder, DateTimeOffset Utc, int Fonts, bool Complete);
public sealed class BackupStore(AppPaths paths, IReadOnlyList<StageTarget> targets)
{ public BackupInfo Create(IReadOnlyMtpSource source, DateTimeOffset now);  public IReadOnlyList<BackupInfo> List();  public byte[]? Original(StageTarget target); }
public sealed class WriteLog(string path)
{
    public void Starting(DateTimeOffset utc, StageStep step, string part, string? sha256);      // on disk before it returns, or throws
    public void Finished(DateTimeOffset utc, StageStep step, string part, StageOutcome outcome, StageReach reach);
    public void Cleared(DateTimeOffset utc, string part);
    public IReadOnlySet<string> Unfinished();      // last entry of the part is Starting, or Finished with Unverified
}
public enum Language { Georgian, English }
public sealed class Settings(string path) { public Language? Language { get; set; } }          // unreadable file: null, never an error
```

Decisions:
- Folder `yyyy-MM-dd HH-mm-ss` in local time, invariant culture, ` (2)` if taken. Written as `<name>.partial`, renamed at the end; removed on failure. Older `.partial` folders are not
  backups: `List` ignores them and the next `Create` removes them.
- Contents: the output of `Inspector.Run` with `ExportFonts`, `originals\<part>.fnt` for recovered originals, `READ ME.txt` in both languages ("Garmin's fonts. Keep them on this PC, do not share
  them."), and `backup.json` (`utc`, `fonts`, `complete`), written last.
- Every exported file is read again and compared with `SHA256SUMS` before the rename. `Complete` is `report.ExitCode == 0`.
- `Original` looks in `fonts\` and `originals\` of all backups, newest first, and returns only bytes whose size and SHA-256 match.

- [ ] **Step 1: Failing tests** (all in a temporary root named `გიორგი test`, one class run under `ka-GE`): contents and names of a backup; two in the same second; Georgian font on the watch →
  original found in `originals\`; damaged exported file, damaged original, missing folder, `backup.json` missing or broken; unreadable font → `Complete == false`; source that throws midway and
  a file in the place of `Backups` → exception and no folder left; stale `.partial` ignored, then removed. Log: `Starting` alone → unfinished; `Finished(StagedVerified)`, `Finished(NotWritten)`
  and `Cleared` → not; `Finished(Unverified)` → unfinished; half a line at the end is ignored and the next entry starts on a new line; a read-only log file makes `Starting` throw. No test output contains `SECRET`.
- [ ] **Step 2:** Run → fail. **Step 3:** Implement. **Step 4:** All tests → pass. **Step 5: Checkpoint.**

### Task 5: States and button rules

**Files:** Create `app/GarminGeorgian.Core/{WatchReading,AppState,Rules,TextId}.cs`; test `RulesTests.cs`

**Interfaces — Consumes:** `StageSurvey`, `WaitingRules`, `FontBuilder`, `BackupInfo`. **Produces:**

```csharp
public enum FontState { Original, Georgian, Unknown }
public enum WaitingState { None, Original, Georgian, Incomplete, Foreign }
public sealed record FontStatus(StageTarget Target, FontState State, WaitingState Waiting, bool WaitingRemovable, IReadOnlyList<byte[]> KnownFiles);
public sealed record WatchReading(string? ModelName, string? Software, bool RightModel, bool KnownSoftware, int FontCount, long? FreeBytes,
    IReadOnlyList<FontStatus> Fonts, bool ForeignWaiting)
{ public static WatchReading From(StageSurvey survey, IReadOnlySet<string> unfinished); }
public sealed record AppState(WatchReading? Reading, IReadOnlyList<BackupInfo> Backups, IReadOnlySet<string> OriginalsOnDisk, IReadOnlySet<string> Unfinished);
public enum AppAction { Read, BackUp, Write, Restore, RemoveWaiting }
public sealed record Availability(bool Enabled, TextId? Reason);
public static class Rules
{
    public const int FontsPerRestart = 3;      // Set to 1 if Task 11 shows that the watch does not load several at once.
    public static Availability For(AppAction action, AppState state);
    public static IReadOnlyList<StageTarget> Next(AppAction action, WatchReading reading, int fontsPerRestart = FontsPerRestart);
}
```

`KnownFiles` comes from the font on the watch: original and build, through `FontBuilder`, or empty if Unknown. Reasons, first match wins:

| Action | Checks in order → `TextId` |
|---|---|
| Read | always enabled |
| BackUp | no reading `ReadFirst`; no fonts `NoFonts` |
| Write | `ReadFirst`; `OtherModel`; incomplete waiting `RemoveFirst`; foreign waiting `RestartFirst`; complete waiting `RestartToLoad`; any Unknown `UnknownFont`; no Original `AllGeorgian`; an original missing on disk `BackUpFirst`; space `NoSpace` |
| Restore | the same with `AllOriginal`, and `BackUpFirst` only for fonts that are Georgian |
| RemoveWaiting | `ReadFirst`; `OtherModel`; none of ours `NothingToRemove`; protected by the watch `Protected` |

- [ ] **Step 1: Failing tests:** one per cell above, plus: free space exactly at the limit is enough and one byte less is not; unknown free space → `NoSpace`; two waiting files for one font → `Foreign`; imported font missing
  or twice → `Unknown`; `Next` never returns more than `fontsPerRestart`, in the approved order.
- [ ] **Step 2:** Run → fail. **Step 3:** Implement. **Step 4:** Pass. **Step 5: Checkpoint.**

### Task 6: Workflow

**Files:** Create `app/GarminGeorgian.Core/{IWatchAccess,WatchedSource,Workflow}.cs`; test `WorkflowTests.cs` (links `../GarminStage.Tests/FakeWatch.cs`)

**Interfaces — Consumes:** Tasks 1 to 5. **Produces:**

```csharp
public interface IWatchAccess { IReadOnlyList<string> DeviceIds(); IReadOnlyMtpSource OpenRead(string id); IStagingWatch OpenWrite(string id, StageTarget target); }
public sealed record Message(TextId Id, params object[] Values) { public bool DoNotUnplug { get; init; } }
public sealed class Workflow(IWatchAccess watch, AppPaths paths, IReadOnlyList<StageTarget> targets, TimeProvider time, int fontsPerRestart = Rules.FontsPerRestart)
{
    public AppState State { get; }  public Message Status { get; }  public string Details { get; }  public event Action? Changed;
    public DateTimeOffset LastAnswer { get; }       // moves whenever the watch answers, also inside a long read
    public void Read();  public void BackUp();  public void Write(bool acceptOtherSoftware);  public void Restore(bool acceptOtherSoftware);  public void RemoveWaiting();
}
```

Decisions:
- Synchronous and single-threaded; nothing here throws to the caller except `InvalidOperationException` when `Rules` forbids the action, or other software was not accepted.
- `Write` and `Restore` use the watch that was read: same single device ID, otherwise nothing is opened for writing, the reading is dropped and the status is `ReadAgain`.
- Order for each font: `log.Starting` (from `before`) → copy → `log.Finished`. If the log cannot be written, nothing is sent: `CannotLog`.
- Every reading clears the log for parts whose waiting file is gone or complete.
- Errors map to `NoWatch`, `SeveralWatches`, `WatchBusy`, `Disconnected`, `CannotReadWatch`, `DiskProblem`, `UnexpectedError`. `Details` gets the exception's **type and code only**.
- After a write or removal that did not succeed: one new reading, then exactly one status:

| Found | `TextId` | `DoNotUnplug` |
|---|---|---|
| Nothing of ours waiting, or only complete copies | `SafeToUnplug` | no |
| An incomplete copy of ours, removable | `RemoveThenLook` | yes |
| Reading failed | `ReconnectAndRead` | yes |
| Removal failed and the copy is still there, or it is protected | `KeepChargingAndAsk` | yes |

- A new `Workflow` whose log has unfinished parts starts with `ReconnectAndRead`.
- Success: `RestartNow`; with fonts left for another round, `RestartThenAgain`. After a reading: `Finished` if all three are Georgian, else `Ready` with the number of fonts that can be written, or the reason of `Write`.

- [ ] **Step 1: Failing tests:** `ReadBackUpWriteRestartRead` (ends in `Finished`, three imported builds) and `RestoreAllAndRestart` (three originals); `OneFontPerRestartNeedsThreeRounds`; each error row and each table row above with
  failures injected at first, second and third copy; `SwappedWatchIsNeverWritten` and `UnpluggedBeforeWritingSendsNothing` (`Creates == 0`); `KilledMidCopyWarnsAtTheNextStart` (exception out of `Create`, new `Workflow` on the
  same paths, `ReconnectAndRead`, then a reading offers the removal); `NoLogNoWrite`; `OtherSoftwareNeedsConsent`; `ChangedFontAfterUpdateAllowsBackupOnly`; `NothingPrivateAnywhere` (`Status`, `Details`, log and backup folder never contain
  `SECRET` or the device ID).
- [ ] **Step 2:** Run → fail. **Step 3:** Implement. **Step 4:** Pass. **Step 5: Checkpoint.**

### Task 7: Texts

**Files:** Create `app/GarminGeorgian.Core/Texts.cs`; test `TextsTests.cs`

**Interfaces — Consumes:** `TextId` (Tasks 5, 6), `Language`. **Produces:** `public static string Texts.Get(Language language, TextId id, params object[] values)` and `public static Language Texts.Default(CultureInfo ui)`.

Exact English copy from the spec: `RestartNow` "Done. Unplug the watch and restart it: hold CTRL until it turns off, then hold CTRL again."; `ReconnectAndRead` "Do not restart the watch. Reconnect it and press Read watch.";
`KeepChargingAndAsk` "Do not restart the watch. Leave it on the charger and send the details to the person who gave you this app."; `UnknownFont` "Garmin changed a font. This app needs a new version."; `WatchBusy` "Close Garmin Express and
Explorer, unplug, reconnect, try again."; `OtherSoftware` "This software version is untested. The fonts are the known ones."; `SafeToUnplug` "It is safe to unplug the watch."

- [ ] **Step 1: Failing tests:** every `TextId` has a non-empty text in both languages; both use the same placeholders; every Georgian text has a letter in U+10D0–U+10F0 and none in U+1C90–U+1CBF; no text contains `SHA`, `MTP`, `.tmp` or
  `handle`; `ka-GE` → Georgian, `en-US` and `de-DE` → English; under `ka-GE` the version still reads `16.12`.
- [ ] **Step 2:** Run → fail. **Step 3:** Write the texts. **Step 4:** Pass. **Step 5: Checkpoint.** The owner checks the Georgian in Task 11.

### Task 8: Windows plumbing

**Files:** Create `app/GarminGeorgian/{GarminGeorgian.csproj,NativeMethods.txt,app.manifest,WindowsWatchAccess.cs,DeviceThread.cs,StayAwake.cs,GarminExpress.cs,SingleInstance.cs}`; tests `DeviceThreadTests.cs`, `SingleInstanceTests.cs`, `AppSafetyTests.cs`

**Interfaces — Produces** (namespace `GarminGeorgian`):

```csharp
internal sealed class WindowsWatchAccess : IWatchAccess      // ReadOnlyWatch.DeviceIds filtered by Mtp.IsGarmin, ReadOnlyWatch.Open, StagingWatch.Open
internal sealed class DeviceThread : IDisposable { public Task Run(Action work); public bool Busy { get; } }   // one background MTA thread, one task at a time
internal sealed class StayAwake : IDisposable                // SetThreadExecutionState(ES_CONTINUOUS | ES_SYSTEM_REQUIRED), undone on Dispose, on the device thread
internal static class GarminExpress { public static bool IsRunning(); }     // process names "express" and "expresstray"; only looks, never stops one
internal sealed class SingleInstance : IDisposable { public static SingleInstance? Claim(string name, Action activated); }   // null: another one runs and was told to show itself
```

Project: `net10.0-windows`, `UseWPF`, `WinExe`, assembly `GarminGeorgian`, references `GarminGeorgian.Core`, `src/GarminInspect` and `stage/GarminStage`, `ValidateExecutableReferencesMatchSelfContained=false` (both are console programs used as libraries).

- [ ] **Step 1: Failing tests:** work runs on one MTA background thread that is not the caller's; a second `Run` while busy throws; an exception reaches the task; `Claim` twice with one name → second is null and `activated` ran once.
  `AppSafetyTests` over `app/**/*.cs`: no `HttpClient`, `System.Net`, `Socket`, `WebClient`, `.Kill(`, `CloseMainWindow`, `CreateObjectWithPropertiesAndData`, `GENERIC_WRITE`; `StagingWatch.Open(` once; `Process.Start` only for a folder. Embedded
  resources of both assemblies: only the letter file, the icon, licences and compiled XAML.
- [ ] **Step 2:** Run → fail. **Step 3:** Implement. **Step 4:** Pass. **Step 5: Checkpoint.**

### Task 9: The window

**Files:** Create `app/GarminGeorgian/{App.xaml,App.xaml.cs,MainWindow.xaml,MainWindow.xaml.cs,MainViewModel.cs,ConfirmDialog.xaml,ConfirmDialog.xaml.cs,AboutWindow.xaml,AboutWindow.xaml.cs,app.ico}`, `tools/make_icon.py`; tests `MainViewModelTests.cs`, `WindowTests.cs`

**Interfaces — Consumes:** `Workflow`, `Rules`, `Texts`, `Settings`, Task 8. **Produces:** `MainViewModel(Workflow workflow, DeviceThread thread, Settings settings, TimeProvider time, IDialogs dialogs)`, with
`interface IDialogs { Consent? Confirm(AppAction action, IReadOnlyList<string> fonts, bool otherSoftware); void OpenFolder(string path); void Copy(string text); }` and `record Consent(bool OtherSoftware)`.

Decisions:
- Layout as in the spec's sketch. Status line in a coloured bar with an icon and text, never colour alone; `DoNotUnplug` is the strongest style. Reasons of disabled buttons are visible text, not only tooltips.
- "Remove waiting copy" shows only when `Rules` enables it or its reason is `Protected`.
- The confirm dialog lists fonts and action, four ticks before a write (synced, battery at least 50%, Garmin Express closed, automatic updates off), a fifth on other software. Its button works only with all ticks. Cancel is the default button.
- If Garmin Express runs, the dialog says so and its button stays off until it is closed.
- Closing the window while busy is refused with a message, unless the watch has not answered for 2 minutes; then a warning shows and closing is allowed.
- The backup line has an "Open backup folder" button and, after a backup, the tip to copy it to a second drive. Details has a Copy button. While copying, the status names the font and "2 of 3".
- The language switch acts at once and is saved. Everything can be reached by keyboard and has a screen reader name.

- [ ] **Step 1: Failing tests:** view model: button states follow `Rules`; no write without consent; busy disables all buttons; closing refused, then allowed after 2 minutes of silence with a fake clock; switching language changes every bound text; status announced as a live region.
  `WindowTests` (STA): main window, dialog and About page open in both languages at 100% and 150% without clipped text (`DesiredSize` within `ActualWidth`), and are rendered to `work/ui/*.png`.
- [ ] **Step 2:** Run → fail. **Step 3:** Implement. **Step 4:** Pass; look at every picture in `work/ui`. **Step 5: Checkpoint.**

### Task 10: One file, guide, documents

**Files:** Create `app/publish.ps1`, `docs/APP-GUIDE.md` (Georgian and English); modify `AGENTS.md`, `README.md`, `docs/RECOVERY.md`, `docs/TEST-PLAN.md`, `docs/PROGRESS.md`

- [ ] **Step 1:** `publish.ps1`: `dotnet publish app/GarminGeorgian -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -o work/app`, then prints size and SHA-256.
  Expected: exactly one `GarminGeorgian.exe`, no other file needed, 70–160 MB.
- [ ] **Step 2:** Start the published file with **no watch connected** (ask the owner to unplug it first). Expected: window opens, all buttons except Read watch are off, Read watch says that no watch is connected. Close it.
- [ ] **Step 3:** Search the `.exe` contents and the repository for Garmin data: no file with a hash from `docs/evidence/baseline-amoled50.md`.
- [ ] **Step 4:** Documents: `AGENTS.md` gets the layout rows, "the app's Write, Restore or Remove against a watch needs the owner's approval each time", and the new commands; `RECOVERY.md`: several fonts per restart, one hash-checked copy is a sufficient backup inside the
  app, `discard --file`, `-64` no longer writable; guide: the usual path, the "unknown publisher" warning, what to do when a copy fails.
- [ ] **Step 5:** Full check: build, all .NET tests, all Python tests, link check of the documents. **Checkpoint.**

### Task 11: On the owner's watch

Needs the owner. Every write is asked for separately and named exactly. Nothing here runs without a clear yes.

- [x] **Step 1:** Read watch and Back up in the app (reading only). Expected: three fonts Georgian, 64 fonts backed up, originals recovered. Compare with `SHA256SUMS` of `20261226-163903`.
- [ ] **Step 2:** Approval 1: Restore all three originals, one restart, Read watch. Expected: three times Garmin original, and diamonds in a test message.
- [ ] **Step 3:** Approval 2: Write the three Georgian fonts, one restart, Read watch. Expected: `Finished`, and Georgian in title, message text and sender.
- [ ] **Step 4:** If only one font was loaded per restart, set `Rules.FontsPerRestart` to 1, publish again and repeat with approval. If the second copy is refused because the first copy's handle changed between sessions, nothing was sent: remove or load the first copy, then decide with
  the owner.
- [ ] **Step 5:** The owner reads all Georgian texts and uses the app once without help. Record the results in `docs/PROGRESS.md` and `docs/TEST-PLAN.md`.
