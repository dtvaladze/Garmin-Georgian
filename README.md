# Georgian notifications on the Garmin Instinct 3 AMOLED

Research and tools to make the watch draw Georgian letters itself in iPhone notifications. No transliteration and no
firmware changes.

**Status: on one watch, the title and the message text of a notification pop-up now show Georgian. Not finished: opened messages, the
notification list, long messages and putting an original font back are not tested yet.**

## Where things stand

- None of the watch's original fonts contains Georgian. Notification pop-ups already use its Korean, Japanese, Chinese, Thai, Hebrew, Arabic and emoji fonts.
- The watch looks for missing letters in the Korean font of the current text size. For the title line that is `006-D8945-50`. We added 66
  Georgian letters and the lari sign to it, left every original character unchanged, and the watch now draws Georgian there.
- The message text is larger and uses `006-D8945-13`. With Georgian added there too, a short test message showed completely.
- The first screen, with the large icon, uses a third size, very likely `006-D8945-46`. Its Georgian version is on the watch.
- `006-D8945-64` was changed as well. No text that uses it has been found so far.
- Putting an original font back has not been tried on this model yet.

## Documents

| Document | Read it for |
|---|---|
| [Progress](docs/PROGRESS.md) | What is done, what is blocked, what is next |
| [Windows setup](docs/SETUP-WINDOWS.md) | Exact commands |
| [Research](docs/RESEARCH.md) | Evidence, sources and ranked hypotheses |
| [Test plan](docs/TEST-PLAN.md) | Gates, test messages, questions for you and your friend |
| [Recovery](docs/RECOVERY.md) | Risks and how to undo a change. Read before approving any write |
| [Device matrix](docs/evidence/device-matrix.md) | Fonts declared by comparable watches |

## Safety

- The inspector opens the watch read-only and contains no code that writes to it. The font tools never touch a watch.
- A separate program, `garmin-stage`, can copy one approved font at a time, or Garmin's original to undo that. Undoing is **not proven** on this model yet. See [Progress](docs/PROGRESS.md) for what it has done on the real watch.
- Every write needs your approval for that specific file.
- Tested on one watch only: Instinct 3 AMOLED 50 mm, software 16.12. The copy tool refuses other models and versions. Use it at your own risk.
- Garmin's fonts are not in this repository. Keep your own exports and builds in `work/`, which Git ignores, and do not share them.

## Credits and licences

Built on research and code from [georgian-for-garmin](https://github.com/lubaretsi/georgian-for-garmin),
[garmin-instinct-armenian](https://github.com/gerasghulyan/garmin-instinct-armenian) and
[GarminFenix6XArmenianAlphabet](https://github.com/HarutLabs/GarminFenix6XArmenianAlphabet), all MIT ([licences](third_party/upstream-licenses)). Georgian letters come
from [Noto Sans Georgian](https://github.com/notofonts/georgian), SIL Open Font License 1.1 ([copy and licence](third_party/noto-sans-georgian/README.txt)).

Unofficial. Not affiliated with or endorsed by Garmin.
