# Windows setup

Run everything in PowerShell from the project folder. Steps 1–4 never touch the watch.

```powershell
Set-Location C:\path\to\Garmin-Georgian  # your copy of this repository
```

## 1. Check what is installed

```powershell
git --version
dotnet --list-sdks
py -3.13 --version
uv --version
```

You need Git, .NET SDK 10.0.4xx (10.0.405 or later), Python 3.13 and uv. Install only what is missing:

```powershell
winget install --exact --id Git.Git
winget install --exact --id Microsoft.DotNet.SDK.10
winget install --exact --id Python.Python.3.13
winget install --exact --id astral-sh.uv
```

Windows may ask for administrator approval while installing these. Nothing else here needs it, and Rust and extra drivers are
not needed. Leave antivirus and TLS checks on.

## 2. Get the reference code

Skip the clone commands if `upstream\` already has these folders, but still run the check below. This downloads source only and
runs nothing from it.

```powershell
git clone https://github.com/lubaretsi/georgian-for-garmin.git upstream\georgian-for-garmin
git -C upstream\georgian-for-garmin checkout --detach be3aa290369859d50a4a8e81bb1cab1cfc5d8b42
git clone https://github.com/gerasghulyan/garmin-instinct-armenian.git upstream\garmin-instinct-armenian
git -C upstream\garmin-instinct-armenian checkout --detach cb5dbb0936a39b8f5b23cadea57fd6052720c222
git clone https://github.com/HarutLabs/GarminFenix6XArmenianAlphabet.git upstream\GarminFenix6XArmenianAlphabet
git -C upstream\GarminFenix6XArmenianAlphabet checkout --detach 8197c066b07b54c34379bef475ef17d3972f0398
```

Check the versions:

```powershell
Get-ChildItem upstream -Directory | ForEach-Object { "$($_.Name) $(git -C $_.FullName rev-parse HEAD)" }
```

The three hashes must match the ones above.

## 3. Python environment

Isolated in `.venv`, with every package pinned by version and hash.

```powershell
uv venv .venv --python 3.13 --allow-existing
uv pip sync --python .venv\Scripts\python.exe --require-hashes tools\requirements.txt
.\.venv\Scripts\python.exe -c "import fontTools, PIL; print(fontTools.version, PIL.__version__)"
```

Expected: `4.63.0 12.3.0`

## 4. Build and test

```powershell
dotnet build -warnaserror
dotnet test
.\.venv\Scripts\python.exe -I -X utf8 tools\evidence_matrix.py --check
```

All three must finish without errors.

## 5. Inspect the watch (read-only)

On the watch, hold **MENU** and open **System**:

1. **About:** note the software version and whether it says AMOLED or Solar.
2. **Software Update:** turn off automatic updates. If an update is already waiting, stop and decide first, because
   it would change what we measure.
3. **USB Mode:** choose **MTP**.

Then:

4. Sync with Garmin Connect and check that your latest activity arrived.
5. On the PC, close Garmin Express, including its tray icon, and any Explorer window showing the watch.
6. Connect the watch with its USB data cable. Unlock it if it has a passcode.

Check that Windows sees it. This opens no session with the watch:

```powershell
dotnet run --project src\GarminInspect -- devices
```

Inspect it and save a local copy of its fonts:

```powershell
dotnet run --project src\GarminInspect -- inspect --export-fonts
```

This can take several minutes: the 50 mm AMOLED holds about 244 MB of fonts. Keep the cable connected until it finishes.

Run the same command a second time, then compare the two copies:

```powershell
$runs = @(Get-ChildItem work\inspect -Directory | Sort-Object Name | Select-Object -Last 2)
$sums = $runs | ForEach-Object { (Get-FileHash "$($_.FullName)\fonts\SHA256SUMS").Hash }
"Copies identical: $($sums.Count -eq 2 -and $sums[0] -eq $sums[1])"
"Emoji font MD5: $((Get-FileHash -Algorithm MD5 "$($runs[-1].FullName)\fonts\006-D8168-21.fnt").Hash.ToLower())"
```

Expected: `Copies identical: True` and MD5 `d249496d79f05dc0ba72ce58e5e13f3a`, which is Garmin's published value for version 2.10.

Results go to a new folder in `work\inspect\` each time:

| File | Contents | Share it? |
|---|---|---|
| `report.md`, `report.json` | Model, firmware, font names, sizes, hashes. Built to leave out serial numbers and unit IDs | Only after you have read both files yourself |
| `fonts\` | Garmin's copyrighted font files | **No.** Local backup only |

The tool asks Windows for read-only access and has no code that writes to a watch. If Windows refuses the watch's hidden file
list, the tool looks files up one by one with the same read-only access. It never asks for more access.

Success is more than a finished run. Check the list in [TEST-PLAN.md](TEST-PLAN.md#a-read-only-inspection).

## If it fails

| Exit code | Meaning | Do this |
|---|---|---|
| 0 | Every declared font was read | Continue with the comparison above |
| 2 | No watch found | Try another cable or USB port; check USB Mode is MTP |
| 3 | More than one Garmin device | Leave only this watch connected |
| 4 | Busy or access denied | Close Garmin Express and Explorer, unplug, reconnect, retry once |
| 5 | Device or data error | Keep the message, including its `0x` code, and stop |
| 6 | Partial: the font list, the font folder or some fonts could not be read | Keep the report and stop; do not repeat many times |

`Unable to find package` during a build means the first build could not download packages from nuget.org.
