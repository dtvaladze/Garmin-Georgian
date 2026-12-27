# Test plan

| Gate | Needs | Status |
|---|---|---|
| A. Read-only inspection | Your go-ahead and the watch on USB | Done |
| B. Offline build | Exported `006-D8945-50.fnt` from this watch | Done. Preview approved by the owner on 2026-12-26 |
| C. One-file experiment | [Every recovery condition](RECOVERY.md#conditions-before-any-write), then your approval of that exact file | Done four times: [results](#c-one-file-experiment) |
| D. Acceptance | Georgian visible after C | Started. All 33 letters and a restore pass; several views are open |
| E. The Windows app on the watch | The finished app, and your approval of each write | Passed on 2026-12-27, done by the owner: [results](#e-the-windows-app-on-the-watch) |

The project is not a success until D passes on the real watch.

## A. Read-only inspection

Commands are in [SETUP-WINDOWS.md](SETUP-WINDOWS.md). Expected results if the watch matches upstream's AMOLED reports:

| | 50 mm | 45 mm |
|---|---|---|
| Part number | `006-B4587-00` | `006-B4586-00` |
| Firmware in upstream reports | 15.19, 16.12 | 16.12 |
| Declared font parts | 64 | 64 |
| Size of declared fonts | 244 MB | 214 MB |

Seven extra `.ttf` fonts may also be present. Newer firmware may differ; that is a finding, not a failure.

**The baseline is accepted only if:**

- the part number is an AMOLED;
- `006-D8168-21.fnt` has status `read`, a size above zero and version 2.10;
- its MD5 is `d249496d79f05dc0ba72ce58e5e13f3a`, Garmin's published value;
- a second export gives the same SHA-256 for every font.

Otherwise stop and decide together. A different version or MD5 is not a fault by itself, but we would then need another way
to prove the file is Garmin's original.

### Baseline on the watch, before any change

Send yourself this message and photograph the pop-up, the notification list and the opened message. Clear other notifications
first, so that no private message or name is in a photo:

> Test გამარჯობა ᲒᲐᲛᲐᲠᲯᲝᲑᲐ 123 ABC 🙂 ©

Note whether Georgian shows as boxes, `?` or nothing, and whether the emoji shows. **If emoji do not show at all in
notifications, hypothesis H1 loses most of its support.**

Done on 2026-12-26 for the pop-up: Georgian shows as diamonds with `?`, on a black background. The emoji was cut off.

### Which fonts do notifications use? No change to the watch

**Done on 2026-12-26 for the pop-up: everything shows except გ.** So H2 goes first. Results: [RESEARCH.md](RESEARCH.md#the-multi-script-test).
The opened message has not been photographed yet.

Have these two messages sent to your phone, one at a time, and photograph the pop-up and the opened message:

> 한 あ 们 ก 🙂 გ

> א ع Ж ©

| Character | Exists on the watch only in | If it shows, notifications use |
|---|---|---|
| 한 | Korean | The Korean font: H2 goes first |
| あ | Japanese | The Japanese font |
| 们 | Simplified Chinese | The Chinese font |
| ก | Thai | The Thai font |
| 🙂 | Emoji `006-D8168-21` | The emoji font: H1 stays possible |
| გ | Nowhere | Expected to stay a diamond |
| א, ع | Hebrew, Arabic | The Hebrew or Arabic font |
| Ж, © | Also normal Roboto characters | For comparison |

A character that shows proves its font is used for **its own** script. Whether that font is also searched for Georgian needs an experiment.

### Questions for you

1. Does the box, or the watch under MENU > System > About, say AMOLED or Solar? Which software version?
2. Which iPhone model and iOS version? Which Garmin Connect version?
3. Is the notification background black or light?
4. Has any font tool ever been used on this watch?

### Questions for your friend (ask first; do not connect their watch without permission)

1. Exact fenix 8 model and firmware?
2. iPhone or Android? Which app showed Georgian, and where: pop-up, list or opened message?
3. Can they receive the exact test message above and send a photo?
4. Was "Georgian for Garmin" or a similar tool ever used on it?

## B. Offline build

```powershell
.\.venv\Scripts\python.exe -I -X utf8 tools\build_georgian.py work\inspect\20261226-163903\fonts\006-D8945-50.fnt
```

This writes the font, a preview and a manifest to `work/build/006-D8945-50/`. It accepts only that font, with the recorded hash.
All points below are met.

- The original decodes and re-encodes byte for byte. If not, stop.
- All 33 Mkhedruli (U+10D0–U+10F0) and 33 Mtavruli (U+1C90–U+1CB0) letters and the lari sign (U+20BE) are present.
- Every original glyph, range, header field and footer is unchanged.
- Two builds from the same inputs have the same SHA-256.
- Malformed and truncated files are rejected.
- You have looked at a preview on a black background.

## C. One-file experiment

Commands: [RECOVERY.md](RECOVERY.md#the-steps).

- **Change:** one file only, `006-D8945-50` (H2). `006-D8168-21` (H1) follows only if it fails. No other font on the watch has
  Georgian, so any Georgian letter in a photo proves that this font was used.
- **Expected if right:** Georgian appears; Korean text or emoji look the same as before.
- **Stop and ask if:** other text or emoji break, the watch restarts by itself, or it is not usable after 10 minutes. See [RECOVERY.md](RECOVERY.md).
- **If Georgian does not show:** inspect again to confirm the import, use the approved restore, confirm the original hash, then plan the other file.

**Result, 2026-12-26:** Georgian shows in the title line; the other scripts look as before; the import is confirmed by checksum. The message text
uses a larger size and still shows diamonds.

**Experiment 2, copied on 2026-12-26:** the same with `006-D8945-64`. The message text still shows diamonds, although the watch loaded the font.

**Experiment 3, copied and loaded on 2026-12-26:** the same with `006-D8945-13`. **Result: Georgian, ₾, Korean, emoji and Latin all show
in the message text** (photo, 2026-12-27).

**Experiment 4, copied and loaded on 2026-12-26:** the same with `006-D8945-46`. Expected if right: the sender's name in Georgian on the first screen, with the
large icon. The owner reports that all is good; a photo of that screen is still missing.

## D. Acceptance

Run every message in every view, then again after a restart.

| Message | Checks |
|---|---|
| `გამარჯობა, როგორ ხარ?` | Everyday text and punctuation |
| `ქართული ანბანი` | Word spacing |
| `ᲒᲐᲛᲐᲠᲯᲝᲑᲐ` | Mtavruli capitals |
| `თბილისი 123 ABC 🙂` | Mixed script, digits, emoji |
| `აბგდევზთიკლმნოპჟრსტუფქღყშჩცძწჭხჯჰ` | All 33 modern letters. **Passed** in the WhatsApp pop-up (photo, 2026-12-27) |
| `TEST BANK: ბარათი *0000, თანხა 12.34 GEL, 12.34 ₾` | Synthetic banking style, no real data |
| A message of 500+ characters | Wrapping and scrolling |

- **Apps:** iMessage/SMS, WhatsApp, Messenger. **Also:** a contact with a Georgian name, and an incoming call from it.
- **Views:** pop-up, opened message, notification history.
- **No regressions:** Latin, Cyrillic, emoji, watch faces, menus, starting an activity.
- **Restore proven: passed** for `006-D8945-64` on 2026-12-27. The original's hash matches after a restart, and Georgian still shows in the pop-up.
- **Firmware updates:** record what happens when one arrives. Never force one.

## E. The Windows app on the watch

**All three steps passed on 2026-12-27**, done by the owner ([result](PROGRESS.md#the-windows-app)). The owner reported the labels of both steps and a readable message
after step 3, but not whether diamonds showed after step 2, nor the sender's screen separately. Repeating step 2 or 3 needs your approval first.

| Step | Expected |
|---|---|
| 1. **Read watch**, then **Back up** (reads only) | Three fonts "Georgian", 64 fonts saved, the three originals recovered with the SHA-256 in [PROGRESS.md](PROGRESS.md#the-build) |
| 2. **Restore** all three originals, one restart, **Read watch** | Three times "Garmin original"; a test message shows diamonds again |
| 3. **Write Georgian**, one restart, **Read watch** | Three times "Georgian"; title, message text and sender show Georgian |

- **If only one font loads per restart:** set `Rules.FontsPerRestart` to 1, build again and repeat, with approval.
- **If the second copy is refused:** do not restart. Read the watch; then decide together whether to load or remove the first copy.
- **Stop and ask if** the app says "Do not restart the watch", or the watch behaves oddly.
- At the end the owner reads all Georgian texts and uses the app once without help.
