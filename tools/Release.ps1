<#
.SYNOPSIS
    Builds the Piloto installer (Velopack) from source: publish win-x64 self-contained + vpk pack.

.DESCRIPTION
    1. Reads the version from Directory.Build.props (<Version>).
    2. dotnet publish src/Piloto/Piloto.csproj, Release, win-x64, self-contained, into a folder (the Velopack default;
       not single-file: the app relaunches itself as a --uia/--ocr helper and loads Tesseract and Whisper native DLLs
       from folders next to the exe) -> obj/publish.
    3. Removes what is useless on Windows x64 (x86/arm64 native DLLs, Piloto.xml) and adds the OCR model
       (models/tessdata/eng.traineddata -> tessdata/, downloaded by tools/Get-Tessdata.ps1 with its hash checked). The
       Whisper model (models/base.bin) NEVER goes into the package; the script stops if it shows up. LICENSE and
       THIRD-PARTY-NOTICES.md go next to the executable.
    4. Extracts the version's release notes from CHANGELOG.md (the "## [<version>]" section) -> obj/release-notes.md.
    5. vpk pack -> Releases/ (Piloto-win-Setup.exe, Piloto-<version>-full.nupkg, Piloto-win-Portable.zip,
       RELEASES and releases.win.json).

    Nothing is published: uploading to GitHub is done by the .github/workflows/release.yml workflow (v* tag) or by a
    manual "vpk upload github".

.PARAMETER SkipPublish
    Reuses obj/publish (only redoes the pack).

.EXAMPLE
    pwsh -NoProfile -File tools/Release.ps1
#>
[CmdletBinding()]
param([switch]$SkipPublish)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$publish = Join-Path $root 'obj/publish'
$output = Join-Path $root 'Releases'
$notes = Join-Path $root 'obj/release-notes.md'
$tessdata = Join-Path $root 'models/tessdata/eng.traineddata'
# The same hash as tools/Get-Tessdata.ps1 (official tessdata_fast 4.1.0).
$tessHash = '7D4322BD2A7749724879683FC3912CB542F19906C83BCC1A52132556427170B2'

# Version: the same one the app shows (AppVersion.Current reads the assembly's informational version).
$version = ([xml](Get-Content -Raw (Join-Path $root 'Directory.Build.props'))).Project.PropertyGroup.Version |
    Where-Object { $_ } | Select-Object -First 1
if (-not $version) { throw 'Version not found in Directory.Build.props' }
Write-Host "Piloto $version"

# The vpk tool must have the same version as the app's Velopack NuGet package.
$package = ([xml](Get-Content -Raw (Join-Path $root 'src/Piloto/Piloto.csproj'))).Project.ItemGroup.PackageReference |
    Where-Object { $_.Include -eq 'Velopack' } | Select-Object -First 1
$vpk = (& vpk --help 2>&1 | Out-String)
if ($vpk -notmatch "Velopack CLI $([regex]::Escape($package.Version))\b") {
    throw "vpk $($package.Version) not found. Install it: dotnet tool install -g vpk --version $($package.Version)"
}

if (-not $SkipPublish) {
    if (Test-Path $publish) { Remove-Item -Recurse -Force $publish }
    & dotnet publish (Join-Path $root 'src/Piloto/Piloto.csproj') -c Release -r win-x64 --self-contained true `
        -p:SatelliteResourceLanguages=pt-BR -o $publish
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed ($LASTEXITCODE)" }

    # x64 only: the x86/arm64 copies of the native DLLs (Tesseract, Whisper) are not loaded by an x64 process.
    foreach ($extra in 'x86', 'runtimes/win-x86', 'runtimes/win-arm64', 'Piloto.xml') {
        $path = Join-Path $publish $extra
        if (Test-Path $path) { Remove-Item -Recurse -Force $path }
    }

    # OCR model (pointing by text): the official tessdata downloaded by tools/Get-Tessdata.ps1.
    if (-not (Test-Path $tessdata)) { throw "Missing $tessdata (run tools/Get-Tessdata.ps1)" }
    if ((Get-FileHash $tessdata -Algorithm SHA256).Hash -ne $tessHash) { throw "Unexpected eng.traineddata: $tessdata" }
    New-Item -ItemType Directory -Force (Join-Path $publish 'tessdata') | Out-Null
    Copy-Item $tessdata (Join-Path $publish 'tessdata/eng.traineddata')
}

# Content checks: what the app loads at runtime is there; the Whisper model is not.
$required = 'Piloto.exe', 'Piloto.dll', 'Velopack.dll', 'LICENSE', 'THIRD-PARTY-NOTICES.md', 'assets/fonts/Inter-Regular.ttf',
    'assets/fonts/OFL-Inter.txt', 'tessdata/eng.traineddata', 'x64/tesseract50.dll', 'x64/leptonica-1.82.0.dll',
    'runtimes/win-x64/whisper.dll'
foreach ($file in $required) {
    if (-not (Test-Path (Join-Path $publish $file))) { throw "Missing from publish: $file" }
}
$whisper = Get-ChildItem -Recurse -File $publish | Where-Object { $_.Name -in 'base.bin' -or $_.Extension -in '.bin', '.gguf' }
if ($whisper) { throw "Model found in the package (not allowed): $($whisper.FullName -join ', ')" }

# Release notes: the CHANGELOG section, without the heading.
$changelog = Get-Content (Join-Path $root 'CHANGELOG.md')
$start = [Array]::FindIndex($changelog, [Predicate[string]] { param($l) $l.StartsWith("## [$version]", [StringComparison]::Ordinal) })
if ($start -lt 0) { throw "CHANGELOG.md has no ## [$version] section" }
$section = $changelog[($start + 1)..($changelog.Length - 1)]
$end = [Array]::FindIndex($section, [Predicate[string]] { param($l) $l -match '^## \[|^\[[^\]]+\]: ' })
if ($end -ge 0) { $section = $section[0..($end - 1)] }
New-Item -ItemType Directory -Force (Split-Path $notes) | Out-Null
(($section -join "`n").Trim() + "`n") | Set-Content -Encoding utf8NoBOM $notes

& vpk pack --packId Piloto --packVersion $version --packDir $publish --mainExe Piloto.exe --packTitle Piloto --runtime win-x64 `
    --packAuthors "Rafael Oliveira" --icon (Join-Path $root 'assets/app.ico') --releaseNotes $notes --outputDir $output
if ($LASTEXITCODE -ne 0) { throw "vpk pack failed ($LASTEXITCODE)" }

Get-ChildItem $output | Format-Table Name, @{ n = 'MB'; e = { [math]::Round($_.Length / 1MB, 1) } } -AutoSize
