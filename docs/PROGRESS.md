# Progress

Updated 2026-12-27.

**Georgian renders in the notification pop-up, title and message text.** [Verified by photo] No transliteration, no firmware change.
Each text size uses its own Korean font, and we added Georgian to these:

| Where | Font | State on the watch | Georgian |
|---|---|---|---|
| Title line of the pop-up | `006-D8945-50` | Loaded [Verified] | Shown: a 12-letter name [Verified by photo] |
| Message text of the pop-up | `006-D8945-13` | Loaded [Verified] | Shown: გამარჯობა and ₾, beside Korean, emoji and Latin [Verified by photo] |
| Sender on the first screen, large icon | `006-D8945-46` | Loaded [Verified] | The owner says "all good"; no photo of this screen [Reported] |
| None found | `006-D8945-64` | Loaded [Verified] | Did not help the message text. Not needed so far |

The last read-only check (2026-12-26, 23:47 UTC): these four fonts have our builds' SHA-256, the other 60 equal the backup, no waiting file is left.

**Not done yet, so the project is not finished:** a proven restore, the opened message, the notification list, all 33 letters and long messages
([acceptance](TEST-PLAN.md#d-acceptance)).

**Next action, owner:** decide whether to put Garmin's original `006-D8945-64` back. That font is not needed, and it would prove that a restore works
on this model. Then the acceptance messages.

All 64 fonts are copied twice with identical checksums ([baseline](evidence/baseline-amoled50.md)). Four files were
ever written to the watch, all on 2026-12-26: `006-D8945-50` at 19:10 UTC, `-64` at 22:50 UTC, `-13` at 23:21 UTC and `-46` at 23:39 UTC.

## Status

| Phase | State |
|---|---|
| 0. Safety, environment, documents | Done |
| 1. Read-only inspection | **Done.** All 64 fonts read twice, identical; emoji font matches Garmin's published MD5 |
| 2. Root cause | **Done** as far as possible without a change to the watch |
| 3. Offline proof of concept | **Done** |
| 4. Device experiment | **Worked** for the title line (`-50`) and the message text (`-13`). `-46` loaded, seen by the owner only. `-64` was the wrong font |
| 5. Acceptance and product | Started: first real messages pass. Restore and the other views are open |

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
- Copy and restore tool `garmin-stage` for exactly these four fonts, one per restart. The full cycle install, restart, restore, restart passes
  on a simulated watch. On the real one: check and copy only, so far.

## The build

| | `006-D8945-50`, title line | `006-D8945-64`, use unknown | `006-D8945-13`, message text | `006-D8945-46`, sender on the first screen [Inferred] |
|---|---|---|---|---|
| State | **On the watch**, imported | On the watch, imported | On the watch, imported | On the watch, imported |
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

## Runs on the watch

All read-only, except the four approved copies. Runs 1 to 13 on 2026-12-26 (UTC); runs 1 to 4 were partial (exit code 6). Reports are in `work/inspect/`.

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

**Why Windows refused in run 4 is unknown.** Upstream opens such files through the same Windows call, but it connects with write access and first
lists the whole storage (`0x1007`). Options:

| Option | Effect | Assessment |
|---|---|---|
| Read each font directly with `GetObject` (`0x1009`) | Standard read command, connection stays read-only | **Chosen by the owner, works** |
| List the whole storage first (`0x1007`), then retry | Read-only, but touches the list of all files | A guess |
| Connect with write access, as upstream does | Windows would no longer block writes | Not recommended |

## Main findings

1. No font on the watch contains Georgian [Verified]. The diamond with `?` comes from the firmware's own Roboto [Inferred].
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
| `dotnet test` | 383 passed, 0 failed: 205 inspector, 178 copy tool |
| `.\.venv\Scripts\python.exe -X utf8 -m unittest discover -s tools -p "test_*.py"` | 80 passed |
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

## Blockers and open questions

- Answered: emoji, Korean, Japanese, Chinese, Thai, Hebrew and Arabic all show in the pop-up (photo, 2026-12-26).
- Which text sizes do the opened message and the notification list use? Another size means another font file. Needs photos.
- Answered: the lari sign ₾ (U+20BE) is in none of the 64 fonts, nor in Google's Roboto, so it is now in the build (owner, 2026-12-26).
- iPhone model and Garmin Connect version. Known: iOS 27.2.1 (owner, 2026-12-26).
- Answered: no font tool was ever used on this watch (owner, 2026-12-26). The checksums agree with that for 54 of 64 fonts;
  the other 10 have no matching published checksum.
- Friend's fenix 8 details, with their permission. Questions are in [TEST-PLAN.md](TEST-PLAN.md).
- I found no report of a completed restore on this model. Replacing an installed font at a restart is now shown on this watch, and a restore is
  the same step with Garmin's file, but it is **not proven** yet. Acceptance needs one real restore. See [RECOVERY.md](RECOVERY.md).

## Who did what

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
