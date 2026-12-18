<#
.SYNOPSIS
    Downloads the OCR model (Tesseract, English) to models/tessdata/eng.traineddata and checks its hash.

.DESCRIPTION
    The file comes from the official tesseract-ocr/tessdata_fast repository, at the pinned 4.1.0 tag. The SHA-256 is
    checked before the file is moved to its final location. Used by CI (quality.yml and release.yml), by
    tools/Release.ps1 (which only checks it) and by developers. If the file already exists with the right hash, nothing
    is downloaded.

.EXAMPLE
    pwsh -NoProfile -File tools/Get-Tessdata.ps1
#>
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$url = 'https://github.com/tesseract-ocr/tessdata_fast/raw/4.1.0/eng.traineddata'
$hash = '7D4322BD2A7749724879683FC3912CB542F19906C83BCC1A52132556427170B2'
$target = Join-Path $root 'models/tessdata/eng.traineddata'

if ((Test-Path $target) -and (Get-FileHash $target -Algorithm SHA256).Hash -eq $hash) {
    Write-Host "eng.traineddata is already at $target"
    return
}

New-Item -ItemType Directory -Force (Split-Path $target) | Out-Null
$partial = "$target.download"
Invoke-WebRequest -Uri $url -OutFile $partial -UseBasicParsing
$actual = (Get-FileHash $partial -Algorithm SHA256).Hash
if ($actual -ne $hash) {
    Remove-Item -Force $partial
    throw "Unexpected eng.traineddata: $actual (expected $hash)"
}
Move-Item -Force $partial $target
Write-Host "eng.traineddata (tessdata_fast 4.1.0) saved to $target"
