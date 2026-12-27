# Research: Georgian notifications on the Instinct 3 AMOLED

Last checked: 2026-12-27. Our own watch: all 64 fonts read; four Korean fonts replaced by versions with Georgian added.

Labels: **[Verified]** read in source code, a raw report or Garmin's own page. **[Reported]** a watch owner
said so. **[Inferred]** our reasoning. **[Unknown]** nobody has shown it.

## Summary

1. **Cause.** None of the watch's original fonts contains Georgian [Verified]. The watch then draws Roboto's own "unknown character" symbol, which is
   in none of the 64 font files, so it comes from the firmware [Inferred from the photo](#root-cause).
2. **Why the Korean attempt (#61) failed.** It imported correctly, but it changed a 25 px font, a size that matches no text style of that
   watch. It does not show that the Korean route fails [Inferred].
3. **What works.** The watch looks for Georgian in the Korean font of the current text size. With Georgian added, `006-D8945-50` serves the title line
   and `006-D8945-13` the message text of a pop-up [Verified by photo](#result-of-experiments-3-and-4).
4. **How it was found.** Before any change, a test message showed Korean, Japanese, Chinese, Thai, Hebrew, Arabic and emoji; only
   Georgian was a diamond [Verified by photo]. Its Korean font is `006-D8945-50` [Inferred from measurements](#the-multi-script-test).
5. Solar and AMOLED share no font parts. Solar files must never be copied to an AMOLED.

## Sources

| Source | Commit | Licence |
|---|---|---|
| [lubaretsi/georgian-for-garmin](https://github.com/lubaretsi/georgian-for-garmin) (v0.4.2) | `be3aa290369859d50a4a8e81bb1cab1cfc5d8b42` | MIT, © 2026 George Lubaretsi |
| [gerasghulyan/garmin-instinct-armenian](https://github.com/gerasghulyan/garmin-instinct-armenian) | `cb5dbb0936a39b8f5b23cadea57fd6052720c222` | MIT, © 2026 George Lubaretsi (derived from the Georgian project) |
| [HarutLabs/GarminFenix6XArmenianAlphabet](https://github.com/HarutLabs/GarminFenix6XArmenianAlphabet) | `8197c066b07b54c34379bef475ef17d3972f0398` | MIT, © 2026 Harutyun Manukyan |
| [notofonts/georgian](https://github.com/notofonts/georgian), tag `NotoSansGeorgian-v2.005` | `c02e5483c2dd63c5cf223845010ebd6e6dc56aec` | SIL OFL 1.1 |
| [Garmin forum thread](https://forums.garmin.com/outdoor-recreation/outdoor-recreation/f/instinct-3/449295/400-instinct-3-solar-still-shows-instead-of-armenian-text-a-30-fitness-band-handles-this-effortlessly/2085574) | read 2026-12-26 | – |
| Garmin device reference: [AMOLED 50mm](https://developer.garmin.com/connect-iq/articles/device-reference/instinct3amoled50mm.html), [45mm](https://developer.garmin.com/connect-iq/articles/device-reference/instinct3amoled45mm.html), [Solar](https://developer.garmin.com/connect-iq/articles/device-reference/instinct3solar45mm.html), [fenix 8](https://developer.garmin.com/connect-iq/articles/device-reference/fenix847mm.html) | read 2026-12-26 | – |

The third repository was not in the assignment. It is linked from
[garmin-instinct-armenian#1](https://github.com/gerasghulyan/garmin-instinct-armenian/issues/1), opened 2026-12-17.

**Dependencies.** Georgian: Rust (edition 2024; `windows` 0.62, `nusb` 0.2.9, `roxmltree` 0.21), Tauri, and Python ≥ 3.11 with
fonttools 4.63.0, Pillow 12.3.0 and jsonschema ≥ 4.20. Armenian: the same plus `curl` and `shasum`, scripted for macOS only. fenix 6X: Python ≥ 3.10, libmtp, macOS/Linux only.

**Code paths that matter**

| Topic | Where |
|---|---|
| Windows MTP access | Georgian `crates/core/src/wpd.rs`, `wpd/device.rs` |
| Finding hidden `ExtData` | Georgian `crates/core/src/extdata.rs` |
| Hidden listing, operation `0x9002` | Georgian `crates/core/src/ops.rs`, `scan_hidden`; sent only if the watch lists it as supported |
| 2-bit `.fnt` codec | Georgian `builder/garmin_fonts/codec.py` |
| 1-bit `.fnt` codec | Armenian `builder/garmin_fonts/codec.py` (adds `MONO`) |
| 8-bit colour `.fnt` codec | fenix 6X `tools/build_armenian_emoji_fnt.py`, `docs/font-format.md` |
| TrueType `.bin` (XOR `0x76` + 16-byte trailer) | Georgian `builder/garmin_fonts/truetype.py` |

## What was tried on the AMOLED

| Issue | Watch | Font patched | Imported? | Result |
|---|---|---|---|---|
| [#74](https://github.com/lubaretsi/georgian-for-garmin/issues/74) | 50 mm, 16.12 | Hebrew TrueType `006-D0952-07/-08` | [Unknown] | [Reported] not displayed correctly |
| [#55](https://github.com/lubaretsi/georgian-for-garmin/issues/55) | 45 mm, 16.12 | Korean `006-D8945-07` | [Unknown] | [Reported] `?` |
| [#57](https://github.com/lubaretsi/georgian-for-garmin/issues/57) | 45 mm, 16.12 | Korean `006-D8945-07` | [Unknown] | [Reported] boxes with `?` |
| [#61](https://github.com/lubaretsi/georgian-for-garmin/issues/61) | 45 mm, 16.12 | Korean `006-D8945-07` | **Yes** [Verified in the report] | [Reported] boxes with `?` (its one-tap answer says question marks) |

[#8](https://github.com/lubaretsi/georgian-for-garmin/issues/8), [#23](https://github.com/lubaretsi/georgian-for-garmin/issues/23) and
[#33](https://github.com/lubaretsi/georgian-for-garmin/issues/33) are font lists that report no install. All results above that name a phone are from Android; no iPhone result was found.

**Transport, import and rendering are separate steps, and #61 separates them.** Before installing (#55, #57) the hidden
listing shows `006-D8945-07.fnt 1823701 ro stock`. In #61 it shows `006-D8945-07.fnt 1831364 ro georgian` with state
`installed`, which upstream defines as the imported `.fnt` holding this build's Georgian. Upstream's
`docs/how-it-works.md` says "whether the watch imported it is unknown"; #61 answers that for the Korean font. Why the text still
showed boxes is not observed anywhere: font selection is the best explanation, not a proven one.

**Corrections to the assignment's starting facts**

- The failures are not "both fonts on both sizes". Hebrew was reported on the 50 mm only, Korean on the 45 mm only.
- The Hebrew attempt in #74 used 0.3.0-beta.2, whose files lacked Garmin's version trailer. It is weak evidence.
  A Forerunner 165 did accept the same beta, and a fenix 6X still failed with the trailer kept, so the trailer
  alone is unlikely to be the cause.
- Solar success on 16.12 comes from a second owner in the forum thread, not from the project's README (15.19).

## Why the 19 px Korean font was a poor target

[Verified] Garmin's device reference gives the 50 mm these Korean text sizes: 24, 30, 33, 36, 44 and 50. Garmin's update
catalog names `006-D8945-07` "Nanum Gothic Bold 19px", the smallest of 11 Korean parts, while others are named
"Size 30", "Size 44" and so on.

[Inferred] `-07` probably serves the smallest text style, and notification text may well use a larger one. Upstream chose
it because its catalog version matched the watch, not because it was known to be the notification size.

## The emoji route

[Reported, with published code] On a fenix 6X (`006-B3291-00`, 28.02), Armenian in the Hebrew fonts failed with `?`.
Armenian in the emoji font `006-D8168-00.fnt` then worked.

| | fenix 6X | Instinct 3 AMOLED |
|---|---|---|
| Emoji part | `006-D8168-00` | `006-D8168-21` (same on 45 and 50 mm) |
| Pixel format | `0x0C03`, 8-bit RGB222 [Verified in code] | "Twemoji Extended 36px RGB565" [Verified: catalog name only] |
| Size | 990,709 bytes | 10,015,193 bytes (catalog and watch reports agree) |
| Hebrew TrueType route | Failed | Failed (weak evidence) |
| Emoji route | **Works** | **Untested** |

Differences that matter for a build:

- No upstream codec handles RGB565. The header flags, transparent colour and any compression are [Unknown] until we
  read the real file.
- In the known format glyph offsets are 24-bit, a limit of 16.7 MB. 66 Georgian glyphs should add well under 1 MB
  [Inferred], so they should fit. The watch also holds a 29 MB font, so larger files may use another layout.
- Emoji glyphs carry fixed colours. fenix 6X letters are black; the AMOLED probably needs light letters on black.

## Root cause

From one photo of a WhatsApp pop-up on our watch (2026-12-26, no fonts changed). The photos show names, so they are not published:

- Every Georgian letter is a filled diamond with `?`; digits and Latin letters are normal. [Verified]
- The diamond has the text's colour and looks the same as U+FFFD in Google's Roboto. No exported font contains U+FFFD, and their
  missing-letter glyphs are boxes or dots. So the symbol comes from the firmware's Roboto. [Inferred]
- The fenix 6X showed the same diamond before its emoji font was patched. [Reported]
- **Text size.** The diamonds are 62 photo pixels apart and the lines 74. Only the style `FONT_TINY` (Roboto, 35 px line) fits: for the
  smaller style the 416 px screen would reach past the printed ring, for larger ones it would end inside the scroll bar. [Inferred]

What this means for each size. Style sizes are Garmin's, from its device reference:

| | Korean text sizes used | Font changed in #61 |
|---|---|---|
| 45 mm | 28, 31, 34, 42, 48 | `006-D8945-07`, 25 px high |
| 50 mm (ours) | 24, **30** (`FONT_TINY`), 33, 36, 44, 50 | – |

Fonts on our watch for `FONT_TINY`, by catalog name and height:

| Script | Part | Height |
|---|---|---:|
| Korean | `006-D8945-50` | 31 |
| Chinese | `006-D8448-69` | 35 |
| Japanese | `006-D8944-36` | 30 |
| Vietnamese | `006-D8946-36` | 35 |

## The multi-script test

A second photo of a WhatsApp pop-up on our watch (2026-12-26, no fonts changed) shows `한 あ 们 ก 🙂 გ © Ж א ع`:

- Every character is drawn except გ, which is the diamond. So this pop-up takes characters from the Korean, Japanese, Chinese, Thai,
  Hebrew, Arabic and emoji fonts. [Verified]
- The emoji image is 36 px wide in its font, which gives the photo's scale: 1.92 photo pixels per screen pixel. Fitting each candidate
  font to the photo, one per script has that scale, and it is also the best match in shape: [Inferred]

| Script | Best match | Its scale | Next candidates |
|---|---|---:|---|
| Korean | `006-D8945-50` | 1.96 | 1.74, 1.70 |
| Japanese | `006-D8944-36` | 1.92 | 1.76, 1.72 |
| Chinese | `006-D8448-69` | 1.92 | 1.78, 1.72 |
| Thai | `006-D8947-66` | 1.94 | 1.80, 2.44 |

- The top of the emoji is cut off by a few pixels. Letters added to the emoji font would have to avoid that area. [Verified]
- Other views, such as the opened message, may use another text size and so another part. Not photographed yet. [Unknown]
- The test shows which fonts serve their own scripts. It does not show whether the Korean font is also searched for Georgian. [Unknown]

## Result of experiment 1

On 2026-12-26 the Georgian build of `006-D8945-50` was copied to the watch and the watch restarted.

- The title line of a WhatsApp pop-up now draws გ. The Korean, Japanese, Chinese, Thai, Hebrew, Arabic and emoji characters beside it
  still show. **H2 is confirmed for this text size.** [Verified by photo]
- So the watch accepts a changed Korean font under its original version number, and searches it for Georgian. [Verified by the same photo:
  no other font on the watch has Georgian]
- After the restart `006-D8945-50.fnt` has exactly our build's SHA-256, the other 63 fonts are unchanged and no `.tmp` is left. [Verified by
  a read-only run]
- The message text of a Messenger pop-up still shows diamonds. [Verified by photo]
- That text is larger. Fitted against Roboto, the ratio of message text to title is 1.18 in one photo and 1.20 in the other. Garmin's
  styles `FONT_SMALL` (42) and `FONT_TINY` (35) have the ratio 1.20; `FONT_GLANCE` (39) would give 1.11. [Inferred]
- For Korean at `FONT_SMALL`, Garmin's reference lists "NanumGothicExtraBold-94, 36". Judged by name, the closest part seemed to be
  `006-D8945-64`. [Corrected below](#experiment-2-the-message-text).

## Experiment 2: the message text

On 2026-12-26 the Georgian build of `006-D8945-64` was copied to the watch. Two photos taken afterwards still show diamonds in the message text.
[Verified by photo] The watch did load the font: its
SHA-256 matched after a restart [Verified], which very likely came before the photos [Inferred].

`-64` was picked from its name and height alone. A closer look says that was **very likely the wrong font**:

- **Size.** All six photos were aligned on the marks printed on the glass (about 1.5 photo pixels rms, 2.2 photo pixels per screen pixel).
  On that common scale the diamonds are 61.6 and 62.2 apart in the title, 74.6 and 74.4 in the message text. The ratio 1.20 is that of
  `FONT_SMALL` (24 pt) to `FONT_TINY` (20 pt); `FONT_GLANCE` (22 pt) would give 1.10. [Verified by measurement]
- **Font sets.** `GarminDevice.xml` lists the script fonts in runs of five: Chinese, Japanese, Korean, Thai, Vietnamese. The four fonts
  matched in the title line are exactly the first four of run 4, although the match was made before the runs were noticed. So a run is
  very likely the set for one text style. [Inferred]

| Run | Chinese | Japanese | Korean | Thai | Vietnamese, by catalog name | Text style |
|---|---|---|---|---|---|---|
| 1 | `8448-23` | `8944-18` | `8945-07` | `8947-05` | `8946-34` Roboto Regular 25 | `FONT_XTINY` [Inferred] |
| 2 | `8448-27` | `8944-22` | `8945-63` | `8947-37` | `8946-36` Roboto Regular 35 | `FONT_GLANCE` [Inferred] |
| 3 | `8448-72`, size 36 | `8944-47`, size 36 | **`8945-13`** | `8947-67` | `8946-38` Roboto Regular 38 | `FONT_SMALL` [Inferred] |
| 4 | `8448-69`, size 30 | `8944-36`, size 30 | `8945-50`, size 30 | `8947-66` | `8946-35` Roboto Regular 32 | `FONT_TINY`, title line |
| 5 | `8448-56` | `8944-46` | `8945-11` | `8947-20` | `8946-37` Roboto **Medium** 36 | [Unknown] |
| 6 | `8448-57` | `8944-54` | `8945-64` | `8947-59` | `8946-39` Roboto **Medium** 39 | [Unknown] |

- Garmin's reference gives `FONT_SMALL` the script size 36, the size of the Chinese and Japanese fonts in run 3. Its Korean font is `006-D8945-13`,
  "Nanum Gothic Bold 27px": 27 pt is 36 px, its height. Run 6 belongs to medium-weight text, and the message text is regular. [Inferred]
- **What would settle it without a write:** a photo of 한 in the message text, matched against the fonts as for the title line.

## A third text size

After `006-D8945-13` was loaded (SHA-256 checked on 2026-12-26, 23:29 UTC), two photos of WhatsApp notifications show:

- The pop-up draws a whole Georgian name in the title line. [Verified by photo] Its message text is only the word "Message", probably because WhatsApp hides
  the content. So this says nothing about `-13`.
- A screen with a large app icon shows the sender as diamonds, in a larger size. [Verified by photo]
- Aligned on the printed marks (1.9 photo pixels rms), those diamonds are 96.1 apart in both lines, against 77.9 and 78.1 for the message text in two other photos.
  The ratio 1.23 is closest to `FONT_MEDIUM` (29 pt to 24 pt: 1.21); `FONT_LARGE` (33 pt) would give 1.38. [Verified by measurement]
- Garmin's reference gives `FONT_MEDIUM` the script size 44. Run 8 of the manifest has it: Chinese `8448-63`, Japanese `8944-48` and Korean
  **`006-D8945-46`**, all "Size 44" in the catalog. [Inferred]

## Result of experiments 3 and 4

- With `006-D8945-13` loaded, the message text of a WhatsApp pop-up shows `한글 გამარჯობა ₾ 🙂 ABC` completely. **H2 is confirmed for this text size
  too**, and with it the reading of the font runs. [Verified by photo]
- `006-D8945-46` is loaded. The owner reports that all is good; there is no photo of the screen it is meant for. [Reported]

## Hypotheses, ranked by evidence and test cost

| # | Hypothesis | For | Against / unknown | Cost |
|---|---|---|---|---|
| H2 | Missing letters are looked up in the script font of the current text size, here `006-D8945-50` | **Confirmed on our watch for the title line and the message text.** Also works this way on the Venu 2 and Lily 2 Active | Opened message and notification list not checked yet | **One file, 2.6 MB** |
| H1 | They are looked up in the emoji font `006-D8168-21` | Fixed the same symptom on a fenix 6X | New format; fixed colour, one height for all text sizes, top rows cut off in the pop-up | One file, 10 MB |
| H3 | They are looked up in the TrueType fonts `006-D9971-00…-03` (Noto Sans SC, Motoya, Nanum Gothic, Pridi) | Never tested | Purpose unknown | Up to 4 large files |
| H4 | Firmware refuses Georgian whatever the fonts hold | Would explain every failure | Georgian works on other Garmin models | Follows from the others failing |

H2 went first and is confirmed for two sizes, which rules out H4. H1 and H3 are now only fallbacks for text that H2 cannot reach.

A test should make its result unambiguous. The Armenian project's idea is useful here: give each patched font a visibly
different mark on one letter, so a photo shows which font was used.

## Other fonts seen on the AMOLED

[Verified in #57 and #61] One 45 mm watch also held seven fonts that its `GarminDevice.xml` does not declare: `Oswald-Regular`,
`-Medium`, `-Bold`, and `Roboto-Regular`, `-Medium`, `-SemiBold`, `-Bold` (`.ttf`, 87–147 KB, read-only). #55 (45 mm) and #33 (50 mm)
do not have them. What installs or uses them is [Unknown]. Roboto is also the watch's normal text typeface, so the inspector reads
them if present. They are not a target for changes.

The 45 and 50 mm watches share 40 of their 64 declared parts. The emoji part is among the shared ones.

## Friend's fenix 8

[Verified] Garmin's reference lists Noto Sans Armenian and Noto Sans Hebrew for the fenix 8 and no font named Georgian.
Those are the fonts that carry added Georgian on the Forerunner 165 and Venu 3. No fenix 8 owner has filed an upstream report.

[Inferred] If the friend's watch shows Georgian, it may have been patched the same way, or newer firmware may include
Georgian. Either way it says little about the Instinct 3 AMOLED, which has none of those fonts. See the questions in
[TEST-PLAN.md](TEST-PLAN.md).

## Our watch

[Verified] On 2026-12-26 Windows listed one Garmin device, named `Instinct 3 - 50mm`, USB product `51EB`. No session was opened.

[Unknown] Whether it is an AMOLED. Upstream's AMOLED reports are named "Instinct 3 - 50mm, **AMOLED**", and a 50 mm Solar
also exists. The hardware part number decides: `006-B4587-00` is the AMOLED 50 mm. Garmin's Solar page, which covers 45 and
50 mm, lists `006-B4585-00` and `006-B4759-00`. **If it is a Solar, this plan changes**, because the Armenian project's method then applies almost directly.

## Method notes

- Part names come from one metadata request to Garmin's update catalog, using upstream's method and placeholder device. No font was downloaded.
  On the 50 mm, four parts were not served (`006-D8448-56`, `-59`, `-61`, `006-D8944-58`), and for six Korean parts the catalog is
  older than the watch. Always build from the watch's own files. Names, sizes and MD5s: [evidence/catalog-amoled50.md](evidence/catalog-amoled50.md).
- Cross-model comparison: [evidence/device-matrix.md](evidence/device-matrix.md), rebuilt by `tools/evidence_matrix.py`.
- Windows can open a portable device read-only: Microsoft documents `WPD_CLIENT_DESIRED_ACCESS` with `GENERIC_READ` for
  [IPortableDevice::Open](https://learn.microsoft.com/en-us/windows/win32/api/portabledeviceapi/nf-portabledeviceapi-iportabledevice-open).
  Upstream does not set it. Our inspector does. `0x9002` works through such a handle if the command is marked
  `WPD_API_OPTION_IOCTL_ACCESS = FILE_READ_ACCESS`; without it Windows refuses [Verified on our watch, 2026-12-26].

## The emoji font on our watch

Decoded on 2026-12-26 from the local copy of `006-D8168-21.fnt`, version 2.10 [Verified unless marked otherwise]:

- Header of 40 bytes, not 36, and flags `0x1403`. The fenix 6X emoji font uses 36 bytes and `0x0C03`, so existing tools cannot patch
  this file unchanged. Our inspector still reports it as "Invalid bitmap header"; the export itself is correct.
- Height 36, baseline 32, 150 ranges, 1,417 characters. No Georgian, no Armenian, no letters; digits, `#`, `*` and symbols.
- The index holds plain 32-bit offsets to records, not to pixels. A simple character has a 12-byte record: no sequence nodes, one image,
  its offset and its width.
- The other 189 records add a tree of 16-byte nodes for sequences such as keycaps: code point, id, image number, first child, child
  count, and a flag of unknown meaning.
- 3,830 images follow, each 36×36 pixels, plain RGB565 without compression (2,592 bytes). They are sorted by id: the code point for a
  simple character, a private number (U+E000 to U+E978) for a sequence. `0xFFFF` is transparent, so white letters
  need `0xFFDF`, which Garmin's own images use too.
- Every width is 36. The record has a width field, and an unused 72-byte block has the size of a 1 px wide image, so narrower images
  probably work [Inferred].

`006-D8448-61.fnt` is larger than the 24-bit offsets in its index can address, so they wrap once. That explains "Unexplained glyph
offset" for this file; it is not damage.
