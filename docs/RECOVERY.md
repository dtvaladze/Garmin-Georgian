# Recovery and its limits

**Four writes have been approved and performed:** the Georgian builds of `006-D8945-50`, `-64`, `-13` and `-46`, all on 2026-12-26. Each approval
also covers restoring Garmin's original of that font. Every other write stays blocked until the conditions below are met for it.

## What we can and cannot back up

- **Can:** font files the watch lets us read from `GARMIN/ExtData`, with SHA-256 hashes.
- **Cannot:** firmware, pairing, Garmin Pay, or fonts inside the firmware. There is no complete backup of a Garmin watch.
- **Before anything else:** sync with Garmin Connect and check that your latest activity arrived. Syncing can also deliver a
  software update, so turn off automatic updates first ([setup, step 5](SETUP-WINDOWS.md#5-inspect-the-watch-read-only)).

## How a font change is expected to work

Steps 1 and 2 are now shown on our watch (2026-12-26, `006-D8945-50`). Step 3 is shown on a Venu 2, **not on an Instinct 3 AMOLED**:

1. A new bitmap font is copied to `GARMIN/ExtData/<part>.tmp`.
2. At the next restart the watch imports it as a hidden, read-only `<part>.fnt` and removes the `.tmp`.
3. Copying Garmin's original as `<part>.tmp` and restarting puts it back.

**Would a restore work on our watch? Likely, not proven.**

- On a Venu 2, upstream put the original 27 px font back this way and Georgian became boxes again. [Reported, on real hardware]
- On an Instinct 3 AMOLED 45 mm, reports before and after #61 show the stock Korean font replaced by a changed one, both read-only `.fnt`
  files of the same name. So this model does replace an installed font at a restart. [Verified in the reports]
- On our own watch the installed `006-D8945-50.fnt` was replaced by our build, confirmed by SHA-256. [Verified]
- A restore is the same step with Garmin's original file. Nobody has reported doing it on this model. [Inferred]

**If a restore failed,** the watch would keep a font with every original character unchanged plus 66 Georgian letters and ₾, provided the
import itself was sound.

The fenix 6X project works differently: it deletes the `.fnt` and writes a new one. **We will not do that.** Deleting the
imported font would leave nothing to fall back on.

## Known risks

| Risk | What we know |
|---|---|
| Restore fails on this model | Not reported by anyone on an Instinct 3 AMOLED. See above for why it should work and what would be left. |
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
| 7 | Owner approves, by file name, the write **and** the matching restore | Met on 2026-12-26. Copy used; restore still available | Met on 2026-12-26. Copy used; restore still available |

**`006-D8945-13`**: conditions 1, 2, 4, 5 and 6 are met as for `-64`. Condition 3 has the same gap: the catalog has only 2.20, the
watch has 2.30; the size equals report #33. Condition 7 was met on 2026-12-26; copy used, restore still available.

**`006-D8945-46`**: conditions 1, 2, 4, 5 and 6 are met as for the others; the file has 5.3 MB. Condition 3 is met: its MD5 equals
Garmin's catalog. Condition 7 was met on 2026-12-26; copy used, restore still available.

Condition 7 covers nothing else. Discarding a waiting file or installing again later needs its own approval.

## The steps

`garmin-stage` is separate from the inspector and is the only program here that can write. It accepts only model `006-B4587-00` with
software 16.12, and only the two files of each font below, by SHA-256. It never overwrites or retries. **Nobody runs it without the owner's approval of that step.**

```powershell
$stage = ".\stage\GarminStage\bin\Debug\net10.0-windows\garmin-stage.exe"
$part = "006-D8945-64"      # or 006-D8945-50
$build = "work\build\$part\$part.georgian.fnt"
$original = "work\inspect\20261226-163903\fonts\$part.fnt"
```

| Font | Install code | Restore code |
|---|---|---|
| `006-D8945-50` | `install-006-D8945-50-cf041a8ac4f9` | `restore-006-D8945-50-afcfb4285c04` |
| `006-D8945-64` | `install-006-D8945-64-2b015026a85d` | `restore-006-D8945-64-76f6669f1fd6` |
| `006-D8945-13` | `install-006-D8945-13-a32fc42bd27b` | `restore-006-D8945-13-9e352b5e6643` |
| `006-D8945-46` | `install-006-D8945-46-0342d956af12` | `restore-006-D8945-46-f245b54ddab8` |

One font per restart. The tool refuses to copy while a file of the other font is waiting.

**Install**

1. Sync with Garmin Connect. Turn off automatic updates. Charge the watch to at least 50%. Close Garmin Express and Explorer.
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
`& $stage discard --part $part --approve "discard-$part"`, after asking. It removes only the waiting `.tmp` of that font, never an imported font.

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
