# Design: Garmin Georgian, a Windows app

Status: approved by the owner on 2026-12-27, after one reading by Codex as an outside builder. State of the build: [PROGRESS.md](../../PROGRESS.md).

Marks: **[Owner]** the owner said or chose it. **[Call]** decided here, open to correction. **[Fact]** shown in this project.

## Why

Notifications on the owner's watch now show Georgian [Fact, by photo], but getting there took command-line tools and an assistant. A Garmin
update may replace the fonts. The owner wants to put them back alone, and to give the app to people with the same watch. [Owner]

## Who

The owner and other owners of the **Instinct 3 AMOLED 50 mm** (`006-B4587-00`). [Owner] They are not technical. Most read Georgian. [Call]

## Goals

1. Read the watch and say in plain words what state it is in. [Owner]
2. Back up its fonts. [Owner]
3. Write the Georgian fonts. [Owner]
4. Restore the old fonts. [Owner]
5. After a Garmin update: work if the fonts are unchanged, otherwise only make a backup. [Owner, option B]

## Not in scope

- Other models, including the 45 mm. The app reads them and offers a backup, nothing more. [Call]
- `006-D8945-64`, or any font besides the three below.
- Firmware, updates, activities, settings, notifications, other languages.
- Going online, telemetry, automatic updates of the app, an installer, code signing. [Call]

## What would make it a failure even if it works

- It writes bytes nobody has tested.
- Someone loses the only copy of an original font.
- Someone unplugs or restarts at the wrong moment because the app was unclear.
- Garmin's fonts end up inside the app or on the internet.

## The three fonts

| Shown to the user as | Font | Original, SHA-256 | Georgian version, SHA-256 |
|---|---|---|---|
| Title line | `006-D8945-50` | `afcfb428…` | `cf041a8a…` |
| Message text | `006-D8945-13` | `9e352b5e…` | `a32fc42b…` |
| Sender's name, first screen | `006-D8945-46` | `f245b54d…` | `0342d956…` |

Full values: `StageTarget.Approved` in `stage/GarminStage.Core/StageTarget.cs`. **The app can write only these six files**, whatever the software
version. That is what makes option B safe: a new software version changes the warning, never the bytes. `006-D8945-64` is also on the approved list today.
It is back to the original and not needed, so it comes off the list, and the last guard in the writer then allows exactly these six. [Call]

## Approaches

**After an update** (the owner chose B):

| | Effect | |
|---|---|---|
| A. Strict | Only software 16.12 | Fails when it is needed most |
| **B. Check the fonts** | Any software on this model if all three fonts are known; otherwise backup only | **Chosen** |
| C. Accept similar fonts | Builds from fonts nobody has seen | Untested files on other people's watches |

**How to build it** [Call]:

| | Trade-off | |
|---|---|---|
| **.NET window on the existing C# code** | Reuses the reader and writer that worked on the watch | **Chosen** |
| Window that starts the command-line tools and Python | Quick, but people would need Python, and errors get lost between programs | Rejected |
| Extend `georgian-for-garmin` (Rust) | Has users and an installer; but it opens the watch for writing even to read, and its fonts do not fix this model. Our findings can still be offered to it later | Rejected for now |

## What the user sees

One window, Georgian and English. It starts in Georgian if Windows is Georgian, otherwise in English; a switch changes it and is remembered. [Call]

```
┌ Garmin Georgian ─────────────────────── ქარ | EN ┐
│ Watch     Instinct 3 AMOLED 50 mm, software 16.12│
│ Backup    64 fonts, 27 Dec 2026, checked         │
│                                                  │
│ Title line             Georgian                  │
│ Message text           Garmin original           │
│ Sender's name          Garmin original           │
│                                                  │
│ ▌ Ready. Two fonts can be written.               │
│ [Read watch] [Back up] [Write Georgian] [Restore]│
│ Details ▸                                        │
└──────────────────────────────────────────────────┘
```

- **One status line** always says what to do next. While copying: "Do not unplug the watch."
- **Details** shows the technical report with a Copy button. It holds no serial number, unit ID, device path or notification content.
- The app reads the watch only when the user presses a button. It does not react to plugging in. [Call]
- About page: unofficial, use at your own risk, licences (Noto OFL, the three MIT projects).

### State of each font

| State | How it is recognised | Shown as |
|---|---|---|
| Original | SHA-256 of the original | Garmin original |
| Georgian | SHA-256 of our build | Georgian |
| Unknown | Any other content, missing, or more than one | Unknown font |

A font can also have a waiting file (`.tmp`), which the watch loads at the next restart:

| Waiting file | How it is recognised | Shown as |
|---|---|---|
| Complete | One of the font's two hashes | Copied, waiting for the restart |
| Incomplete, ours | The beginning of one of the font's two files, with a size that fits; or an empty file after an unfinished copy of this font in this PC's log | Incomplete copy; can be removed |
| Doubtful | Empty, cut off, or anything else after an unfinished copy in the log | Incomplete copy; "do not restart", cannot be removed by the app |
| Not ours | Anything else, for any font on the watch | Another program or a Garmin update has files waiting |

The app never touches a file that is not ours, and the log alone never proves that a file is ours. [Changed on 2026-12-27 after the code review] For files that are not ours it asks the user to restart the watch first, so that the watch can load it, and then to read again. [Call]

### When a button works

| Button | Conditions |
|---|---|
| Read watch | Always, unless a task is running |
| Back up | A Garmin watch with readable fonts, any model |
| Write Georgian | Right model; no font Unknown, at least one Original; no waiting file of any kind; checked originals of all three fonts on this PC; space for all copies plus 16 MB |
| Restore | Right model; no font Unknown, at least one Georgian; no waiting file of any kind; a checked original for each Georgian font; space as above |
| Remove waiting copy | Right model; a complete or incomplete waiting file that is ours, and that the watch does not protect. If one is incomplete, only that one goes. Not while it is the only original left. Removes only that `.tmp`, never a loaded font |

A disabled button always has its reason next to it. All conditions are checked again on the watch right before **each** copy, for all three fonts.

**Confirmation before every write and removal.** A dialog names the fonts and the action. Before a write it asks the user to confirm: synced with Garmin
Connect, battery at least 50%, Garmin Express closed, automatic updates off. If Garmin Express runs, the app asks to close it and never stops it itself. On
software other than 16.12 the dialog adds: "This software version is untested. The fonts are the known ones." and needs an extra tick. [Call]

### The usual path

1. Read watch → Back up → Write Georgian → confirm.
2. The app copies the fonts one after another, reads each back, and compares it.
3. "Done. Unplug the watch and restart it: hold CTRL until it turns off, then hold CTRL again."
4. The user reconnects and presses Read watch. All three show Georgian: "Finished."

If a copy is still waiting after a restart, the app offers two ways on: restart again, or remove the waiting copy. If a font shows Original and nothing is
waiting, the watch did not load it, and Write works again.

## Backups

- Folder: `%LOCALAPPDATA%\GarminGeorgian\Backups\<date time>`, with a button "Open backup folder". **Not Documents:** Windows often syncs that to OneDrive, and
  Garmin's fonts would be uploaded. One folder per backup, never overwritten or deleted by the app. [Call]
- Contents: every font the watch lets us read, `SHA256SUMS`, and the report. About 244 MB. The app suggests copying it to a second drive.
- Every file is read again from disk and compared. A backup is **complete** if every listed font was read and compared; otherwise it is marked incomplete.
- **What unlocks writing:** checked originals of the three fonts, from any backup made by the app. One copy is enough here, because the SHA-256 already proves the
  content. For the same reason it does not matter which watch of this model it came from. [Call]
- **Recovered originals.** If the watch already holds a Georgian version, the app removes the added letters and gets Garmin's original back. Checked once offline for
  all three fonts: identical byte for byte. [Fact] The code for it is new and gets its own tests. The app saves the result under `originals\` in the
  backup. If the hash does not match, that original counts as missing.
- The hash is checked again right before a write.
- A backup is written under a temporary name and renamed at the end. A full or read-only disk is an error message, never something that looks like a backup.

## Building the Georgian fonts

- The app holds the 67 Georgian characters in the three sizes as ready pixels, about 50 KB, made from Noto Sans Georgian (OFL). No Garmin data.
- Original from the user's backup + letters = Georgian version. The SHA-256 must equal the proven build, or nothing is written.
- Checked offline for all three fonts. [Fact] So the app needs no Python and draws no letters itself.
- A script in `tools/` makes the letter file from Noto; a test checks that the file in the repository is current.

## Parts

| Part | Does | Notes |
|---|---|---|
| `app/GarminGeorgian.Core` | Font reading and writing (port of `tools/bitmap_font.py`), letters, backups, font states, button rules, the order of steps | No Windows or window code, fully testable |
| `app/GarminGeorgian` | The window (WPF, .NET 10), texts in two languages | Thin: shows what Core decides |
| `src/` | Reading the watch | As is |
| `stage/` | Writing to the watch | Changed as below |

**Changes in `stage/`:**

1. *Several fonts before one restart.* Today a second font is refused while another waits. New: a run may include several approved fonts. A waiting file is
   accepted only if this same run made it and it still has the same handle, name, size and hash.
2. *All three fonts and every waiting file* are checked before each copy, not only the font being written. Today other waiting files go unnoticed
   unless they belong to an approved font.
3. *Results say how far a copy got:* nothing sent, sending started, or committed but not confirmed, with the file it concerns.
4. *Removal checks the content first*, by the rules above. Today it looks only at the name and the protection.
5. *Other software versions.* The check for 16.12 can be relaxed by an explicit setting that only the app's extra tick turns on. `garmin-stage` keeps
   refusing other versions.
6. *Progress* reports per font.

The reader and writer stay in separate connections as today; the writing connection opens only for a confirmed write.

**Threads.** All work with the watch runs on one background thread that meets the Windows device interface's needs. The window never freezes. There is no
Cancel during a copy; closing the window then is refused with an explanation, and Windows is kept from sleeping. If the watch has not answered for two
minutes, the app says so, allows closing, and treats the copy as interrupted. [Call]

## When something goes wrong

| Case | What the app does |
|---|---|
| No watch, or more than one Garmin | Says so |
| Watch busy | "Close Garmin Express and Explorer, unplug, reconnect, try again." |
| Other model | Backup only, with the reason |
| A font is Unknown, for example after an update | Backup only: "Garmin changed a font. This app needs a new version." Details can be copied and sent to the owner |
| Any other error | A plain sentence, and the technical text in Details without private data. Never retried automatically |

**After a copy fails,** the app first looks again, reading only, and then gives exactly one of these answers:

| What it finds | What it says |
|---|---|
| Nothing of ours is waiting, or only complete and checked copies | "It is safe to unplug the watch." The rows show which fonts were copied |
| An incomplete or unconfirmed copy | "Do not restart the watch." Offers to remove that copy, then looks again |
| The connection is gone | "Do not restart the watch. Reconnect it and press Read watch." It says the same at the next start, until a reading clears it |
| Removing failed too | "Do not restart the watch. Leave it on the charger and send the details to the person who gave you this app, or report them on the project page (see About)." |

If the second of three copies fails, the app stops. The first stays and may be loaded by a restart.

Every write and removal goes to a log in `%LOCALAPPDATA%\GarminGeorgian\Logs`, before it starts and after it ends: time, font, hashes, result. Nothing private.
The next start uses it to recognise an interrupted copy. [Call]

## Rules that stay

- The six known files only; every copy is read back and compared, all of them once more at the end; never overwrite, never delete a loaded font, never
  retry alone.
- Garmin's fonts and backups stay on the user's PC. The app says so in the backup folder and on the About page.
- `docs/RECOVERY.md` and `AGENTS.md` are updated to match: several fonts per restart, and one hash-checked copy as a sufficient backup inside the app.
- For agents, `AGENTS.md` gets a new line: running the app's Write, Restore or Remove against a watch needs the owner's approval each time, like
  `garmin-stage`.

## Delivery

- One `GarminGeorgian.exe` for 64-bit Windows 10 (22H2) and 11, with .NET included, roughly 70–160 MB. Unsigned, so Windows may warn about an unknown
  publisher; a short guide in both languages explains that. [Call]
- Built on this PC. Publishing it anywhere is a separate decision by the owner.

## Checking that it works

1. **Automated:** the font code gives the same bytes as the Python version on synthetic fonts; every row of the state, button and error tables; backup
   damage, full disk, missing folder; several fonts per run on the simulated watch, with failures at each step; no private data in any
   message, report or log; both languages complete.
2. **With the real fonts, on this PC only:** build and recover all three, compare with the known hashes. Skipped where the files do not exist.
3. **On the owner's watch, each write approved first:** restore all three originals in one go and restart once; then write all three Georgian fonts and restart
   once. This also answers the open question of whether the watch loads several fonts in one restart.
4. **If it does not load several at once,** the released app copies one font per restart and leads through three rounds. This is decided once, by the result
   of step 3, and is a fixed setting in the app, not something it finds out on each watch. The screens work for both.

Done means: Restore and Write have both worked on the owner's watch with the released setting, and the owner has used the app without help.

## Left to the builder

Layout details, icon, exact wording in both languages (the owner checks the Georgian), test structure, class names.

## Known limits

- Proven on one watch. A person with the same model but other font files gets backup only.
- How the watch treats changed fonts during a Garmin update is unknown. If an update replaces them with the same originals, one click writes them again.
