# Progress

Updated 2026-12-27.

**Georgian renders in the notification pop-up, title and message text.** [Verified by photo] No transliteration, no firmware change.
Each text size uses its own Korean font, and we added Georgian to these:

| Where | Font | State on the watch | Georgian |
|---|---|---|---|
| Title line of the pop-up | `006-D8945-50` | Loaded [Verified] | Shown: a 12-letter name [Verified by photo] |
| Message text of the pop-up | `006-D8945-13` | Loaded [Verified] | Shown: all 33 letters over three lines, and ₾ beside Korean, emoji and Latin [Verified by photo] |
| Sender on the first screen, large icon | `006-D8945-46` | Loaded [Verified] | The owner says "all good"; no photo of this screen [Reported] |
| None found | `006-D8945-64` | **Garmin's original again** [Verified] | Did not help the message text, so it was put back |

**A restore works on this watch.** [Verified] Garmin's original `006-D8945-64` was copied back on 2026-12-26 at 23:58 UTC. After a restart the font has the
original's size and SHA-256 `76f6669f…`, contains no Georgian, and no waiting file is left. The pop-up still draws Georgian.

The last comparison of all fonts, before the app's test (2026-12-27, 09:48 UTC, by the Windows app): `-50`, `-13` and `-46` have our builds' SHA-256, the other 61 fonts equal the backup.

**Not done yet, so the project is not finished:** photos of the first screen with the large icon, the opened message and the notification list; long
messages; iMessage or SMS, and Messenger with the final fonts ([acceptance](TEST-PLAN.md#d-acceptance)).

**The Windows app passed its first real test** (owner, 2026-12-27, [steps](TEST-PLAN.md#e-the-windows-app-on-the-watch)). It put Garmin's three originals back, then
wrote the three Georgian fonts again, with one restart each time. Afterwards the owner read three times "Georgian" and says a Georgian message is readable
[Reported]. Every copy was read back identical before its restart [Verified by the app's log].
**Next action:** nothing on the watch. The owner updates the text of the v1.0.0 release page and decides about publishing the ads. **Owner:** report any diamonds in the views above.

All 64 fonts are copied twice with identical checksums ([baseline](evidence/baseline-amoled50.md)). `garmin-stage` made
five copies, all on 2026-12-26: the Georgian `006-D8945-50` at 19:10 UTC, `-64` at 22:50, `-13` at 23:21 and `-46` at 23:39, and Garmin's
original `-64` at 23:58. The app made six on 2026-12-27: the three originals at 12:38 UTC and the three Georgian fonts at 12:43 UTC.

## Status

| Phase | State |
|---|---|
| 0. Safety, environment, documents | Done |
| 1. Read-only inspection | **Done.** All 64 fonts read twice, identical; emoji font matches Garmin's published MD5 |
| 2. Root cause | **Done** as far as possible without a change to the watch |
| 3. Offline proof of concept | **Done** |
| 4. Device experiment | **Worked** for the title line (`-50`) and the message text (`-13`). `-46` loaded, seen by the owner only. `-64` was the wrong font |
| 5. Acceptance and product | Started: first real messages, all 33 letters and a restore pass. Other views are open. The Windows app has read, backed up, restored and written the watch |

## Done

- Three upstream repositories cloned and pinned by commit. The third, for the fenix 6X, was found during research. No upstream command was run.
- Issues #8, #23, #33, #55, #57, #61 and #74 read, plus the fenix 6 thread #6 and the Garmin forum thread.
- [Device matrix](evidence/device-matrix.md) generated from upstream's pinned reports; the script refuses any other version of them.
- [Garmin's catalog data](evidence/catalog-amoled50.md) saved for the AMOLED's fonts: names, versions, sizes, MD5s. No font downloaded.
- Read-only inspector: `src/`, `tests/`.
- Python environment created with hash-pinned packages.
- Emoji font reader and writer, offline only: `tools/emoji_font.py`.
- Reader and writer for the plain 2-bit fonts: `tools/bitmap_font.py`.
- Georgian build: `tools/build_georgian.py`, from Noto Sans Georgian (OFL, in `third_party/`).
- Free-space reading in the inspector.
- Copy and restore tool `garmin-stage`. It did all five copies on the watch, one per restart. Since 2026-12-27 it accepts only `-50`, `-13` and `-46`.

## The build

| | `006-D8945-50`, title line | `006-D8945-64`, use unknown | `006-D8945-13`, message text | `006-D8945-46`, sender on the first screen [Inferred] |
|---|---|---|---|---|
| State | **On the watch**, imported | Was on the watch; original restored | On the watch, imported | On the watch, imported |
| Original | 2,632,608 bytes, version 2.20, SHA-256 `afcfb4285c04e55a33a8f778121e977e4baddee3e96d1138ff76b6e5dbb19963` | 4,011,909 bytes, version 2.10, SHA-256 `76f6669f1fd6ef1088793526914c28060b3b06fb4d05b7243f1abbe0dfe21b89` | 3,652,189 bytes, version 2.30, SHA-256 `9e352b5e6643809bc46470b2b5b8d2b581145b5739cc3ddaab4f1c646c3e6763` | 5,288,565 bytes, version 2.00, SHA-256 `f245b54ddab8d3168497657dd365c8b6252b0d14afc29770f58a399a18c3e5af` |
| Result | 2,644,134 bytes, same version, SHA-256 `cf041a8ac4f950cd30481773110c37cf7c029b31aa360082cfc4fd78b29655d0` | 4,028,641 bytes, same version, SHA-256 `2b015026a85dff409717058cc094f9d7f6d5fe3c8360ec9c266349a67fa0f435` | 3,668,477 bytes, same version, SHA-256 `a32fc42bd27b299b33afd95ee8846156d6374219b23db2c0095c9143805f1b83` | 5,312,013 bytes, same version, SHA-256 `0342d956af12786cb98e372103df1af2882b4d95ee28cc2ee322a12703d71418` |
| Letter size | Noto Regular at 29.25 px; parts below the baseline shortened to 83% | Noto Regular at 36.75 px; shortened to 76% | Noto Regular at 36.75 px; shortened to 76% | Noto Regular at 44 px; shortened to 73% |

All four:

| | |
|---|---|
| Added | 33 Mkhedruli letters, 33 Mtavruli letters and the lari sign ₾ (owner's choice) |
| Unchanged | All 11,957 original characters, the missing-character box, header values and footer. Confirmed by a second reader that shares no code |
| Letters | Same height as the font's own `x`. Parts below the baseline are shortened so that they fit |

Repeated builds of `-50` give the same file. The version number stays the same; the watch imported `-50` anyway.

## The Windows app

Asked for and approved by the owner on 2026-12-27: read the watch, back up its fonts, write the Georgian fonts, restore the originals. For the owner and
people with the same watch. [Design](superpowers/specs/2026-12-27-windows-app-design.md), [plan](superpowers/plans/2026-12-27-windows-app.md),
[guide](APP-GUIDE.md).

- It needs no Python and contains no Garmin data: the Georgian font is the watch's own original plus 67 letters. Removing them gives the original back,
  byte for byte. Both directions checked offline for all three fonts [Verified].
- It can write only six known files: three Georgian fonts and their originals, by SHA-256. The writing code is the one `garmin-stage` uses.
- After an update with unchanged fonts it warns and asks (owner's choice). If Garmin changed a font, it only makes a backup.
- **First use on the watch, reading only** (owner, 2026-12-27, 09:48 UTC): it saved 64 fonts, 244,253,291 bytes. Compared byte for byte with both exports of
  2026-12-26: 61 identical; `-50`, `-13` and `-46` are our Georgian builds; the originals the app recovered from them equal Garmin's. No file was waiting, and
  the reports hold no serial number, unit ID or device path [Verified].
- **First writes on the watch** (owner, 2026-12-27): Restore at 12:38 UTC, Write at 12:43 UTC, three fonts each. The watch loads three waiting fonts in one
  restart, and the second and third copy were accepted, so `Rules.FontsPerRestart` stays 3. After the second restart the
  owner read three times "Georgian", and a message is readable [Reported]. No export was made after the test, so the other 61 fonts were not compared again.

## Runs on the watch

All read-only, except the approved copies and the owner's own use of the app. Runs 1 to 14 on 2026-12-26 (UTC), run 15 on 2026-12-27; runs 1 to 4 were partial (exit code 6). Reports are in `work/inspect/`.

| Run | Result | Conclusion |
|---|---|---|
| 1 | Instinct 3 AMOLED 50 mm, `006-B4587-00`, software 16.12, 64 declared fonts. Hidden listing `0x9002` denied by Windows. 1,089 lookups found the folder `ExtData`, no fonts | Verified: model and software |
| 2 | Commands now marked `FILE_READ_ACCESS`. `0x9002` accepted and found `ExtData`; no fonts recorded | Verified: `0x9002` works on a `GENERIC_READ` handle |
| 3 | The watch lists 64 hidden objects in `ExtData`, as many as it declares. Windows gave no usable details for any of them | The files are very likely there. The cause given after run 2 (a missing original file name) was wrong or incomplete |
| 4 | Asked directly (`0x1008`), the watch described all 64 fonts: hidden, read-only, 244,202,029 bytes in total. Windows refused to open each one: "not found" (`0x80070490`) | Verified: every font has the same size as in report #33 (same model and software). 54 also match Garmin's catalog; for 6 the catalog has an older version, for 4 it has none |
| 5 and 6 | With `GetObject` (`0x1009`), approved by the owner, all 64 fonts were read in 20 seconds. Both copies are identical | Verified: 54 fonts, including the emoji font, have the MD5 Garmin publishes. The other 10 cannot be checked that way |
| 7 | Approved by the owner. 2,129,264,640 bytes free; all 64 fonts read again, exit code 0. No fonts copied | Verified: enough space, and all 64 checksums still equal the backup |
| Copy | The approved copy of the `-50` build, 19:10 UTC, then the owner restarted the watch | Verified: read back identical before the restart |
| 8 | 22:42 UTC, after the restart, exit code 0. `006-D8945-50.fnt` is hidden, read-only, 2,644,134 bytes, with our build's SHA-256; 33 Mkhedruli and 33 Mtavruli letters. 2,129,166,336 bytes free | Verified: the watch imported our file unchanged, the other 63 fonts equal the backup, no `.tmp` left |
| 9 | 22:49 UTC, just before the second copy. Same result as run 8 | Verified: `006-D8945-64` was still the original |
| Copy | The approved copy of the `-64` build, 22:50 UTC, exit code 0 | Verified: read back identical; the imported font unchanged |
| 10 | 23:20 UTC, after the second restart, exit code 0. `006-D8945-64.fnt` has our build's SHA-256, as does `-50`; no `.tmp` left | Verified: `-64` imported unchanged, the other 62 fonts equal the backup |
| Copy | The approved copy of the `-13` build, 23:21 UTC, exit code 0 | Verified: read back identical; the imported font unchanged |
| 11 | 23:29 UTC, after the third restart, exit code 0. `-50`, `-64` and `-13` have our builds' SHA-256; no `.tmp` left | Verified: `-13` imported unchanged, the other 61 fonts equal the backup |
| 12 | 23:39 UTC, just before the fourth copy. Same result as run 11 | Verified: `006-D8945-46` was still the original |
| Copy | The approved copy of the `-46` build, 23:39 UTC, exit code 0 | Verified: read back identical; the imported font unchanged |
| 13 | 23:47 UTC, after the fourth restart, exit code 0. All four Georgian fonts have our builds' SHA-256; no `.tmp` left | Verified: `-46` imported unchanged, `-50` survived four restarts, the other 60 fonts equal the backup |
| 14 | 23:58 UTC, just before the restore. Same result as run 13 | Verified: our `-64` was still loaded |
| Restore | The approved copy of Garmin's original `-64`, 23:58 UTC, exit code 0 | Verified: read back identical. The effect needs a restart |
| 15 | 00:04 UTC, after the fifth restart, exit code 0. `-64` has the original's SHA-256, is hidden and read-only; no `.tmp` left | **Verified: a restore works on this watch.** 61 fonts equal the backup, our other three are unchanged |
| App: Restore | Owner, 2026-12-27, 12:38 UTC. `-50`, `-13` and `-46` copied in 15 seconds, then one restart. Owner: "all three say Garmin original" | Each copy read back identical [Verified by the app's log]. All three loaded in one restart [Reported; the log agrees: the app writes Georgian only over a loaded original, with nothing waiting, and it then wrote all three] |
| App: Write | Owner, 12:42 to 12:43 UTC. The three Georgian builds copied in 15 seconds | Each copy read back identical [Verified by the app's log]. After one restart the owner says: "all three say Georgian, message is readable" [Reported] |

**Why Windows refused in run 4 is unknown.** Upstream opens such files through the same Windows call, but it connects with write access and first
lists the whole storage (`0x1007`). Options:

| Option | Effect | Assessment |
|---|---|---|
| Read each font directly with `GetObject` (`0x1009`) | Standard read command, connection stays read-only | **Chosen by the owner, works** |
| List the whole storage first (`0x1007`), then retry | Read-only, but touches the list of all files | A guess |
| Connect with write access, as upstream does | Windows would no longer block writes | Not recommended |

## Main findings

1. None of the watch's original fonts contains Georgian [Verified]. The diamond with `?` comes from the firmware's own Roboto [Inferred].
2. The Korean attempt in #61 changed a font size that no text style of that watch uses. It does not rule the Korean route out [Inferred].
3. Pop-ups search the Korean font of the current text size for Georgian: `006-D8945-50` for the title line [Verified]. Each text size
   needs its own font.
4. The emoji font's format is fully decoded: our reader rebuilds the real file byte for byte [Verified].
5. The Armenian method, adding letters to a font the watch already searches, can be adapted. Its files cannot: the Solar uses 1-bit fonts
   and none of the AMOLED's parts.

Details: [RESEARCH.md](RESEARCH.md#root-cause).

## Test results

| Command | Result |
|---|---|
| `dotnet build -warnaserror` | 0 warnings, 0 errors |
| `dotnet test` | 813 passed, 0 failed, 0 skipped: 205 inspector, 334 copy tool, 274 app |
| `app\publish.ps1` | One file, 65 MB. No Garmin font data found inside. Started without a watch: the window shows, and **Read watch** says that no watch was found |
| `.\.venv\Scripts\python.exe -X utf8 -m unittest discover -s tools -p "test_*.py"` | 83 passed |
| `tools\emoji_font.py` on both copies of the real emoji font | Round trip identical |
| `tools\bitmap_font.py` on the real fonts | 53 of 54 plain 2-bit fonts identical; the other is refused as too large |
| `tools\build_georgian.py` on the real `006-D8945-50` | Same SHA-256 every time |
| `.\.venv\Scripts\python.exe -I -X utf8 tools\evidence_matrix.py --check` | Up to date |

Verified on the watch: read-only opening, finding all hidden fonts, and reading them completely. Each export matches its checksum list on disk.

## Decisions

| Decision | Why | Cost if wrong |
|---|---|---|
| Write our own inspector instead of running upstream's program | Upstream's release can also install, opens the watch read-write and cannot export fonts | Some duplicated work |
| Open with `GENERIC_READ` and never retry with more access | Windows itself then helps prevent writes | Hidden fonts may not be listed; we would stop and ask |
| Test Korean `006-D8945-50` first, emoji second (reversed on 2026-12-26) | Korean shows in the pop-up; letters take the text's colour and size | One extra experiment |
| Leave out historical letters (U+10F1 and up, Asomtavruli, Nuskhuri) | Not used in modern messages | They show as a diamond, as today |
| Mark every command as a read-only IOCTL | Documented by Microsoft; Windows otherwise refuses it on our handle | None: it asks for less access |
| Stop the run when a transfer breaks off or the watch times out | The connection can be out of step afterwards | Unplug, reconnect, run again |
| Published on GitHub at the owner's request (2026-12-27), without Garmin fonts, exports or photos | The repository is public | Published files can be copied by anyone, even if deleted later |
| `garmin-stage discard` removes a waiting file only if its content is ours (2026-12-27) | The name alone does not prove who made it | A damaged copy that is not the beginning of a known file cannot be removed with our programs |
| The app's window is drawn without the graphics card (2026-12-27) | With it, the window stayed white on the owner's PC (one NVIDIA card), and so did a tiny test program. Cause in Windows or the driver not known | None noticed: the window is small and still |
| The app can be downloaded from GitHub's Releases page, at the owner's request (2026-12-27) | GitHub builds it from the tagged source, so no local file gets in. Marked as an early version until the app passed its test on the owner's watch the same day | Strangers can use it. It refuses other models, changes only known fonts and asks before every write |
| Facebook ads are in `ads/facebook`, made with ElevenLabs at the owner's request (2026-12-27): six pictures, one video, texts. In the repository at the owner's request, without the separate music and sound files. Not yet published on Facebook | Each one names the model and says "unofficial". They waited for the app's test on a real watch, which passed the same day; "early version" was then removed | An ad for something shown to work on one watch only. ElevenLabs' terms (read 2026-12-27) allow music and sounds in the video, not as separate files |
| The ElevenLabs key is only in `.env`, which Git ignores. The app and its tools do not use it | Only the ads needed it | None |
| Restore and Write tested with the app on the owner's watch (2026-12-27). First declined, then the owner asked how to test | The app is public and the ads promise that it works | The watch has no Georgian between the two restarts |
| The app copies up to three fonts before one restart | Fewer restarts. Every copy is still checked by itself | If the watch loads only one, `Rules.FontsPerRestart` becomes 1 |

## Blockers and open questions

- Answered: emoji, Korean, Japanese, Chinese, Thai, Hebrew and Arabic all show in the pop-up (photo, 2026-12-26).
- Which text sizes do the opened message and the notification list use? Another size means another font file. Needs photos.
- Answered: the lari sign ₾ (U+20BE) is in none of the 64 fonts, nor in Google's Roboto, so it is now in the build (owner, 2026-12-26).
- iPhone model and Garmin Connect version. Known: iOS 27.2.1 (owner, 2026-12-26).
- Answered: no font tool was ever used on this watch (owner, 2026-12-26). The checksums agree with that for 54 of 64 fonts;
  the other 10 have no matching published checksum.
- Friend's fenix 8 details, with their permission. Questions are in [TEST-PLAN.md](TEST-PLAN.md).
- Answered: a restore works on this model, shown on this watch with `006-D8945-64` (2026-12-27). See [RECOVERY.md](RECOVERY.md).

## Who did what

- **The Windows app:** Codex wrote the copying of several fonts, the survey, the removal rules and the connection to Windows. Claude wrote the font code,
  backups, log, rules, workflow, texts and window. Codex reviewed Claude's part three times; what was right and can really happen was fixed, tests first. The worst: an
  interrupted copy in the log allowed removing any file with the same name, and a copy that broke after its check could still lead to "restart the watch".
- **Second font:** Claude built and checked the font, wrote the documents and ran the watch. Codex extended the copy tool to it (tests first) and
  made it refuse a copy while the other font is still waiting. Claude reviewed that change and found nothing to fix.
- **Third font:** Claude measured the photos, found the font sets and built `-13`. Codex added it to the copy tool and questioned the reasoning: `-13` is
  the leading candidate but not proven, and a photo of Korean letters in the message text could decide without a write.
- **Fourth font:** Claude measured the size and built `-46`. Codex added it to the copy tool and a test that covers every allowed font size. It also found that the
  build script stops with an unhandled error if a font has an empty `x`. Not fixed: the script accepts only four known fonts, and none has that.
- **Copy tool:** Codex wrote the logic and the simulated watch, Claude wrote the Windows part. Codex reviewed that part in four
  rounds and every finding was fixed. Above all, the tool now asks the watch itself about a new or deleted file instead of trusting
  Windows, and refuses to write if Windows lists anything it cannot identify.
- **Phase 3:** Codex wrote `bitmap_font.py` from Claude's description, without seeing Garmin files; Claude tested it on the real fonts
  (53 of the 54 plain 2-bit fonts round-trip; the other is larger than the format's 24-bit offsets). Claude wrote `build_georgian.py`; Codex
  reviewed it and found four weaknesses and two test gaps, all fixed. The tests now fail if letters are shifted by a row or mirrored.
  Codex also found that the new free-space question could lose a finished export's checksums; it is now asked before the fonts.
- **After run 1:** Claude ran the watch and wrote the fixes; Codex reviewed each one, and stopped the second run until a broken
  transfer ended the session.
- **Phase 2:** Codex wrote the emoji font reader and its tests from Claude's description, without seeing Garmin files. Claude did the
  analysis and tested the reader on the real font. The first version rejected it because Claude's description of the image order was
  wrong; the corrected one passes.
- **Codex:** wrote the inspector; reviewed the documents and Claude's code change (17 findings); fixed the six that concerned the code.
- **Claude:** research, documents, matrix and catalog data; reviewed both rounds of Codex's code and made small fixes, each with a test.

Codex's review corrected the restart button (CTRL, not LIGHT), added the automatic-update risk, and found seven undeclared fonts
the inspector would have skipped. One finding was partly rejected: #61 does say "still boxes with ?" in its notes.
