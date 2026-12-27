# Builds the one file people start: work\app\GarminGeorgian.exe. Needs the internet once, for the .NET files that go inside.
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$out = Join-Path $root 'work\app'
if (Test-Path $out) { Remove-Item -Recurse -Force -Confirm:$false $out }
dotnet publish (Join-Path $PSScriptRoot 'GarminGeorgian\GarminGeorgian.csproj') -c Release -r win-x64 --self-contained -warnaserror `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true `
    -p:DebugType=none -p:DebugSymbols=false -o $out
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
$files = @(Get-ChildItem -Recurse -File $out)
if ($files.Count -ne 1 -or $files[0].Name -ne 'GarminGeorgian.exe') { throw "Expected one file, found: $($files.Name -join ', ')" }
'{0}: {1:N0} bytes, SHA-256 {2}' -f $files[0].FullName, $files[0].Length, (Get-FileHash $files[0].FullName).Hash.ToLowerInvariant()
