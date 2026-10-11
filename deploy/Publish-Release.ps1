<#
.SYNOPSIS
  Builds one release folder: the three hosts and the EF migration bundle. Runs on the build machine; touches no server.

.DESCRIPTION
  deploy\Publish-Release.ps1 -Version 1.0.0
  Output: artifacts\<Version>\web, api, jobs, efbundle.exe, VERSION.txt
  The tests run first. A release is not built from a red build.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string] $Version,
    [string] $OutputRoot = (Join-Path $PSScriptRoot '..\artifacts'),
    [switch] $SkipTests
)

$ErrorActionPreference = 'Stop'
$repo = Resolve-Path (Join-Path $PSScriptRoot '..')
$out = Join-Path $OutputRoot $Version
if (Test-Path $out) { throw "The release folder $out already exists. A version is built once; choose a new version." }

Push-Location $repo
try {
    if (-not $SkipTests) {
        Write-Host '== tests' -ForegroundColor Cyan
        dotnet test --nologo
        if ($LASTEXITCODE -ne 0) { throw 'The tests failed. No release is built from a red build.' }
    }

    New-Item -ItemType Directory -Path $out | Out-Null
    foreach ($host_ in @(@{ Name = 'web'; Project = 'src/Bmp.Web' }, @{ Name = 'api'; Project = 'src/Bmp.Api' }, @{ Name = 'jobs'; Project = 'src/Bmp.Jobs' })) {
        Write-Host "== publish $($host_.Name)" -ForegroundColor Cyan
        dotnet publish $host_.Project -c Release -o (Join-Path $out $host_.Name) --nologo -p:Version=$Version
        if ($LASTEXITCODE -ne 0) { throw "Publishing $($host_.Name) failed." }
    }

    Write-Host '== migration bundle' -ForegroundColor Cyan
    dotnet tool restore | Out-Null
    dotnet ef migrations bundle --project src/Bmp.Infrastructure --self-contained -r win-x64 --output (Join-Path $out 'efbundle.exe') --force
    if ($LASTEXITCODE -ne 0) { throw 'Building the migration bundle failed.' }

    $commit = (git rev-parse --short HEAD)
    "$Version ($commit) built $(Get-Date -Format 'yyyy-MM-dd HH:mm')" | Set-Content (Join-Path $out 'VERSION.txt')
    Write-Host "Release $Version is in $out" -ForegroundColor Green
}
finally {
    Pop-Location
}
