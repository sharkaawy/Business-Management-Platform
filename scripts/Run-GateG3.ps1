<#
.SYNOPSIS
    Exit gate G3 (Project Plan v2.0, Phase 4): the stock concurrency suite must pass at least 20 consecutive times.

.DESCRIPTION
    Runs the tests tagged Gate=G3 repeatedly and stops at the first failure. Reconciliation is part of every test, so a
    green run also means zero drift (R6, R7). Needs SQL Server as the integration tests do.

.EXAMPLE
    pwsh scripts/Run-GateG3.ps1 -Runs 20
#>
param(
    [int]$Runs = 20,
    [string]$Project = "tests/Bmp.Integration.Tests"
)

$ErrorActionPreference = "Stop"
dotnet build $Project --nologo -v q
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

for ($i = 1; $i -le $Runs; $i++) {
    $started = Get-Date
    dotnet test $Project --no-build --nologo --filter "Gate=G3" | Out-Host
    if ($LASTEXITCODE -ne 0) {
        Write-Host "G3 FAILED on run $i of $Runs. The gate needs $Runs consecutive green runs." -ForegroundColor Red
        exit 1
    }

    Write-Host ("Run {0}/{1} green in {2:N0}s" -f $i, $Runs, ((Get-Date) - $started).TotalSeconds) -ForegroundColor Green
}

Write-Host "G3 passed: $Runs consecutive green runs." -ForegroundColor Green
