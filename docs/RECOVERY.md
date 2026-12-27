# Recovery and its limits

**With `garmin-stage`, four installations and one restore have been approved and performed.** The installations: the Georgian builds of `006-D8945-50`, `-64`, `-13` and `-46`, all on 2026-12-26. Each approval
also covers restoring Garmin's original of that font. Garmin's original `006-D8945-64` was
copied back the same day, and after a restart the watch had it again. On 2026-12-27 the owner used the Windows app to put the originals of `-50`, `-13` and `-46`
back and to write their Georgian versions again. Every other write stays blocked until the conditions below are met for it.

## What we can and cannot back up

- **Can:** font files the watch lets us read from `GARMIN/ExtData`, with SHA-256 hashes.
- **Cannot:** firmware, pairing, Garmin Pay, or fonts inside the firmware. There is no complete backup of a Garmin watch.
- **Before anything else:** sync with Garmin Connect and check that your latest activity arrived. Syncing can also deliver a
  software update, so turn off automatic updates first ([setup, step 5](SETUP-WINDOWS.md#5-inspect-the-watch-read-only)).

## How a font change is expected to work

All three steps are shown on our watch, an Instinct 3 AMOLED 50 mm with software 16.12:

1. A new bitmap font is copied to `GARMIN/ExtData/<part>.tmp`.
2. At the next restart the watch imports it as a hidden, read-only `<part>.fnt` and removes the `.tmp`.
3. Copying Garmin's original as `<part>.tmp` and restarting puts it back.

**A restore works.** On 2026-12-26 the installed Georgian `006-D8945-64.fnt` was replaced by Garmin's original, copied as `.tmp`. After a restart the
font had the original's size and SHA-256 again. [Verified] Limits of this result:

- One watch and one software version. The check by SHA-256 was done for this one font.
- The app's restore of the other three (2026-12-27) loaded in one restart, by the owner's reading of the app: three times "Garmin original". [Reported]
- `-64` is a font for which Garmin's catalog has no matching checksum. The file is the one read from this watch before any change.
- On a Venu 2, upstream reports the same for another font. [Reported]

**If a later restore failed,** the watch would keep a font with every original character unchanged plus 66 Georgian letters and ₾, provided the
import itself was sound. A damaged import could leave something else.

The fenix 6X project works differently: it deletes the `.fnt` and writes a new one. **We will not do that.** Deleting the
imported font would leave nothing to fall back on.

## Known risks

| Risk | What we know |
|---|---|
| Restore fails | It worked twice on this watch: one font, then three together. Another model or software version may behave differently. |
| Slow or frozen first start | The Solar project saw a blank or frozen screen for a few minutes with about 13 MB of new fonts. `006-D8945-50` is 2.6 MB, `006-D8945-64` 4.0 MB. |
| Cable pulled or crash during a copy | A partial `.tmp` could be left behind and imported at the next restart. |
| Korean text damaged | The candidate file holds the Korean letters for this text size. The build leaves them unchanged. |
| Garmin update replaces the font | Likely after a firmware update. The effect of an update on a changed font is unknown. |

## Conditions before any write

| # | Condition | `006-D8945-50` | `006-D8945-64` |
|---|---|---|---|
| 1 | Model, part number and firmware read from this watch | Met: `006-B4587-00`, 16.12. Check again on the day; automatic updates off | Met: read again on 2026-12-26, 22:42 UTC |
| 2 | Original exported twice with identical hashes, and copied to a second disk | Met: two identical exports; second copy made by the owner (2026-12-26, their statement) | Met: same two exports and the same second copy |
| 3 | Proven to be Garmin's original | Met: MD5 equals [Garmin's catalog](evidence/catalog-amoled50.md) | **Not provable by MD5:** the catalog has only the older 2.00, the watch has 2.10. For it: the size equals report #33 (same model and software), and no font tool was used before the export (owner) |
| 4 | Build keeps every original character and passes the offline checks | Met: `tools/build_georgian.py`, confirmed by a second reader | Met: the same |
| 5 | Enough free space on the watch | Met: 2.1 GB free on 2026-12-26; the file has 2.6 MB | Met: 2.1 GB free; the file has 4.0 MB |
| 6 | Write and restore steps written down and rehearsed on a fake watch | Met: [the steps](#the-steps), rehearsed by the tests in `tests/GarminStage.Tests` | Met: the same tool and tests |
| 7 | Owner approves, by file name, the write **and** the matching restore | Met on 2026-12-26. Used. The owner restored and rewrote it with the app on 2026-12-27; an agent needs a new approval for either | Met on 2026-12-26. Copy and restore both used; this font can no longer be written |

**`006-D8945-13`**: conditions 1, 2, 4, 5 and 6 are met as for `-64`. Condition 3 has the same gap: the catalog has only 2.20, the
watch has 2.30; the size equals report #33. Condition 7 was met on 2026-12-26 and is used up, as for `-50`.

**`006-D8945-46`**: conditions 1, 2, 4, 5 and 6 are met as for the others; the file has 5.3 MB. Condition 3 is met: its MD5 equals
Garmin's catalog. Condition 7 was met on 2026-12-26 and is used up, as for `-50`.

**Inside the Windows app** condition 2 is simpler: one backup is enough, because the app accepts an original only with the exact SHA-256 above. If the
watch already holds a Georgian version, the app gets the original back by removing the added letters; the result must have that SHA-256 too.

Condition 7 covers nothing else. Discarding a waiting file or installing again later needs its own approval.

## The steps

The Windows app does all of this with buttons ([guide](APP-GUIDE.md)). The commands below remain for repairs.

`garmin-stage` is separate from the inspector. Only it and the app, which uses the same writing code, can write. It accepts only model `006-B4587-00` with
software 16.12, and only the two files of each font below, by SHA-256. It never overwrites or retries. **Nobody runs it without the owner's approval of that step.**

```powershell
$stage = ".\stage\GarminStage\bin\Debug\net10.0-windows\garmin-stage.exe"
$part = "006-D8945-50"      # or 006-D8945-13, 006-D8945-46
$build = "work\build\$part\$part.georgian.fnt"
$original = "work\inspect\20261226-163903\fonts\$part.fnt"
```

| Font | Install code | Restore code |
|---|---|---|
| `006-D8945-50` | `install-006-D8945-50-cf041a8ac4f9` | `restore-006-D8945-50-afcfb4285c04` |
| `006-D8945-13` | `install-006-D8945-13-a32fc42bd27b` | `restore-006-D8945-13-9e352b5e6643` |
| `006-D8945-46` | `install-006-D8945-46-0342d956af12` | `restore-006-D8945-46-f245b54ddab8` |

One font per restart with this tool; it refuses to copy while any other file is waiting. The app copies all three before one restart, and the
watch loaded all three both times (owner, 2026-12-27). [Reported] `006-D8945-64` is back to its original and can no longer be written.

**Install**

1. Turn off automatic updates. Sync with Garmin Connect. Charge the watch to at least 50%. Close Garmin Express and Explorer.
2. Check only, writes nothing: `& $stage install --part $part --file $build`
3. Copy: `& $stage install --part $part --file $build --approve CODE`
4. Only after "staged and verified": unplug, then restart the watch by holding **CTRL**. Allow up to 10 minutes.
5. Reconnect and inspect, read-only. Expected: the font has the SHA-256 of the build, and no `.tmp` is left.
6. Send the test messages and take photos.

**Restore Garmin's original**

1. Check only: `& $stage restore --part $part --file $original`
2. Copy: `& $stage restore --part $part --file $original --approve CODE`
3. Unplug, restart and inspect as above. Expected: the SHA-256 of the original.

**If a copy ends as "Unverified":** do not unplug or restart. A waiting file can be removed with
`& $stage discard --part $part --file $build --approve "discard-$part"`, after asking. `--file` is the file that was being copied: `$build` after an
interrupted install, `$original` after an interrupted restore. Half a copy is removed only if it is the beginning of that file. It removes only the waiting `.tmp` of that font, never an imported font.

| Exit code | Meaning |
|---|---|
| 0 | Done, or the check passed |
| 1 | Wrong command or approval code. No watch was opened |
| 2 | Refused. Nothing was changed |
| 3 | Unverified. Leave the watch connected and ask |

## If something goes wrong

1. **A copy was interrupted:** do not restart the watch. Leave it connected and ask before discarding the partial file ([the steps](#the-steps)).
2. **The first start is slow:** put the watch on its charger and wait. Ten minutes is when to stop and ask, not proof that
   the import has finished. Interrupting it may not be safe.
3. **The watch works but text or emoji look wrong:** connect USB and use the approved restore step.
4. **It is still stuck after we have agreed to restart it:** Garmin's manual says to hold **CTRL** until it turns off, then hold
   **CTRL** to turn it on ([Garmin: restarting your watch](https://www8.garmin.com/manuals/webhelp/GUID-2DA54DF8-8084-40ED-954F-EDA09C13B47F/EN-US/GUID-626CD309-6FCC-4960-81DE-382682FFEC60.html)).
5. **It shows recovery mode or will not start:** stop and contact Garmin Support. Do not choose a reset option.

This project never uses a factory reset, firmware flashing, bootloader changes or signature bypasses.
