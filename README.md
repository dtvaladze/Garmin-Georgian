# Georgian notifications on the Garmin Instinct 3 AMOLED

Research and tools to make the watch draw Georgian letters itself in iPhone notifications. No transliteration and no
firmware changes.

**Status: on one watch, the title and the message text of a notification pop-up now show Georgian. Putting an original font back works too.
Not finished: opened messages, the notification list and long messages are not tested yet.**

## Download the app

**[Download GarminGeorgian.exe](https://github.com/dtvaladze/Garmin-Georgian/releases/download/v1.0.0/GarminGeorgian.exe)** (65 MB, 64-bit Windows 10 or 11) · [Guide in Georgian and English](docs/APP-GUIDE.md)

**[ჩამოტვირთეთ GarminGeorgian.exe](https://github.com/dtvaladze/Garmin-Georgian/releases/download/v1.0.0/GarminGeorgian.exe)** · [სახელმძღვანელო](docs/APP-GUIDE.md#ქართული)

- Only for the **Instinct 3 AMOLED 50 mm**. It reads the watch, backs up its fonts, writes the Georgian fonts and puts the originals back.
- **Early version:** reading and backing up worked on a real watch. Writing and restoring with the app are tested only on simulated watches so far. Use it at your own risk.
- It is not digitally signed, so Windows may warn about an unknown publisher: **More info → Run anyway**. Download it only from this project.

GitHub builds the file from the source in this repository ([release.yml](.github/workflows/release.yml)). All versions: [Releases](https://github.com/dtvaladze/Garmin-Georgian/releases).

## Where things stand

- None of the watch's original fonts contains Georgian. Notification pop-ups already use its Korean, Japanese, Chinese, Thai, Hebrew, Arabic and emoji fonts.
- The watch looks for missing letters in the Korean font of the current text size. For the title line that is `006-D8945-50`. We added 66
  Georgian letters and the lari sign to it, left every original character unchanged, and the watch now draws Georgian there.
- The message text is larger and uses `006-D8945-13`. With Georgian added there too, all 33 letters show.
- The first screen, with the large icon, uses a third size, very likely `006-D8945-46`. Its Georgian version is on the watch.
- `006-D8945-64` was changed as well, did not help, and was put back: after a restart the watch had Garmin's original again.

## Documents

| Document | Read it for |
|---|---|
| [Progress](docs/PROGRESS.md) | What is done, what is blocked, what is next |
| [App guide](docs/APP-GUIDE.md) | Using the Windows app, in Georgian and English |
| [Windows setup](docs/SETUP-WINDOWS.md) | Exact commands |
| [Research](docs/RESEARCH.md) | Evidence, sources and ranked hypotheses |
| [Test plan](docs/TEST-PLAN.md) | Gates, test messages, questions for you and your friend |
| [Recovery](docs/RECOVERY.md) | Risks and how to undo a change. Read before approving any write |
| [Device matrix](docs/evidence/device-matrix.md) | Fonts declared by comparable watches |

## Safety

- The inspector opens the watch read-only and contains no code that writes to it. The font tools never touch a watch.
- Two programs can write: the Windows app in `app/`, and `garmin-stage` for repairs. Both can copy only six known files: three Georgian fonts and their
  originals, by SHA-256. Undoing worked in one test, with one font. The app has read and backed up a real watch, but **has not written to one yet**. See [Progress](docs/PROGRESS.md) for what it has done on the real watch.
- Every write needs your confirmation.
- Tested on one watch only: Instinct 3 AMOLED 50 mm, software 16.12. Both refuse other models. `garmin-stage` also refuses other versions; the app warns and asks before it writes or restores. Use it at your own risk.
- Garmin's fonts are not in this repository. Keep your own exports and builds in `work/`, which Git ignores, and do not share them.

## Credits and licences

Built on research and code from [georgian-for-garmin](https://github.com/lubaretsi/georgian-for-garmin),
[garmin-instinct-armenian](https://github.com/gerasghulyan/garmin-instinct-armenian) and
[GarminFenix6XArmenianAlphabet](https://github.com/HarutLabs/GarminFenix6XArmenianAlphabet), all MIT ([licences](third_party/upstream-licenses)). Georgian letters come
from [Noto Sans Georgian](https://github.com/notofonts/georgian), SIL Open Font License 1.1 ([copy and licence](third_party/noto-sans-georgian/README.txt)).
The app contains the .NET runtime, MIT ([licence and notices](third_party/dotnet)).

Unofficial. Not affiliated with or endorsed by Garmin.
