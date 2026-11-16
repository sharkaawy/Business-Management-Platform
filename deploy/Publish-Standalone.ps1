<#
.SYNOPSIS
  Builds the single-machine demonstration package (Bmp.Standalone): a Windows x64 folder with its own .NET runtime, zipped.

.DESCRIPTION
  deploy\Publish-Standalone.ps1 -Version 1.0.0
  The package is for showing the platform on one machine (see deploy\standalone.md). It is NOT a production release: use
  Publish-Release.ps1 and the IIS runbooks for that.
  Output: artifacts\standalone\BMP-Standalone-<version>-win-x64\ and the same folder as a .zip beside it.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string] $Version,
    [switch] $SkipTests
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root

if (-not $SkipTests) {
    Write-Host '== Tests (a red build produces no package)' -ForegroundColor Cyan
    dotnet test BusinessManagementPlatform.slnx -c Release
    if ($LASTEXITCODE -ne 0) { throw 'The tests failed; no package was made.' }
}

$name = "BMP-Standalone-$Version-win-x64"
$out = Join-Path $root "artifacts\standalone\$name"
if (Test-Path $out) { Remove-Item $out -Recurse -Force }

Write-Host '== Publish' -ForegroundColor Cyan
dotnet publish src\Bmp.Standalone -c Release -r win-x64 --self-contained true -p:Version=$Version -o $out
if ($LASTEXITCODE -ne 0) { throw 'dotnet publish failed.' }

# Nothing from a developer machine travels with the package.
Get-ChildItem $out -Include 'bmp.settings.json', 'machine-secrets.json' -Recurse -File | Remove-Item -Force
Get-ChildItem $out -Recurse -Filter '*.pdb' | Remove-Item -Force

"BMP Standalone $Version`r`nBuilt $((Get-Date).ToUniversalTime().ToString('yyyy-MM-dd HH:mm')) UTC" | Set-Content (Join-Path $out 'VERSION.txt') -Encoding utf8

Write-Host '== Zip' -ForegroundColor Cyan
$zip = "$out.zip"
if (Test-Path $zip) { Remove-Item $zip -Force }
Compress-Archive -Path "$out\*" -DestinationPath $zip
Write-Host "Done: $zip" -ForegroundColor Green
