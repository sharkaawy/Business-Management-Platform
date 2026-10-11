<#
.SYNOPSIS
  Puts one release on one environment: backup, offline, migrate, copy, start, check. Run on the server by the person who owns it.

.DESCRIPTION
  deploy\Deploy-Release.ps1 -Environment Staging -Release D:\Releases\1.0.0 -Server .\SQLEXPRESS -Database BMP_DB
  The connection string is read from the environment variable ConnectionStrings__DefaultConnection (the same one the sites use).
  It is never written to the screen or to a file.

  Order, and why:
   1. A full backup of the database, verified. There is no switch to skip it (R27): a migration without a restore path is not allowed.
   2. The sites show app_offline.htm and the Jobs service stops, so nothing writes during the change.
   3. The files being replaced are copied aside (the file rollback).
   4. The migration bundle runs. If it fails the old files are still in place, the sites stay OFFLINE and nothing is replaced:
      follow deploy\rollback.md (the database may be partly migrated; the backup from step 1 is the way back).
   5. The new files are copied, the sites come back, the Jobs service starts.
   6. /health/ready of both sites must answer Healthy. If not, the old files are put back automatically and the sites are left
      offline for the person to decide about the database (deploy\rollback.md).
#>
[CmdletBinding(SupportsShouldProcess)]
param(
    [Parameter(Mandatory)] [ValidateSet('Staging', 'Production')] [string] $Environment,
    [Parameter(Mandatory)] [string] $Release,
    [Parameter(Mandatory)] [string] $Server,
    [Parameter(Mandatory)] [string] $Database,
    [string] $BackupFolder = 'D:\BMP\backups',
    [string] $WebPath = 'D:\BMP\sites\web',
    [string] $ApiPath = 'D:\BMP\sites\api',
    [string] $JobsPath = 'D:\BMP\sites\jobs',
    [string] $WebSite = 'BMP Web',
    [string] $ApiSite = 'BMP Api',
    [string] $JobsService = 'BMP Jobs',
    [Parameter(Mandatory)] [string] $WebUrl,
    [Parameter(Mandatory)] [string] $ApiUrl
)

$ErrorActionPreference = 'Stop'
$stamp = Get-Date -Format 'yyyyMMdd-HHmmss'
$version = (Get-Content (Join-Path $Release 'VERSION.txt') -ErrorAction Stop | Select-Object -First 1).Split(' ')[0]
$backup = Join-Path $BackupFolder "$Database-pre-$version-$stamp.bak"
$snapshot = Join-Path $BackupFolder "files-pre-$version-$stamp"

function Step([string] $text) { Write-Host "== $text" -ForegroundColor Cyan }

function Invoke-Sql([string] $query) {
    sqlcmd -S $Server -E -b -Q $query | Out-Host
    if ($LASTEXITCODE -ne 0) { throw "SQL failed: $query" }
}

function Wait-Ready([string] $url) {
    for ($i = 0; $i -lt 24; $i++) {
        try {
            $answer = (Invoke-WebRequest -Uri "$url/health/ready" -UseBasicParsing -TimeoutSec 10).Content.Trim()
            if ($answer -eq 'Healthy') { return $true }
        } catch { }
        Start-Sleep -Seconds 5
    }
    return $false
}

function Set-Offline([string] $path, [bool] $offline) {
    $file = Join-Path $path 'app_offline.htm'
    if ($offline) { '<html><body><h1>Updating. Back in a few minutes.</h1></body></html>' | Set-Content $file } elseif (Test-Path $file) { Remove-Item $file }
}

function Copy-Site([string] $from, [string] $to) {
    # Mirror the release, but keep the logs and the offline marker of the target.
    robocopy $from $to /MIR /XD logs /XF app_offline.htm /NFL /NDL /NJH /NJS /NP | Out-Null
    if ($LASTEXITCODE -ge 8) { throw "Copying $from to $to failed (robocopy $LASTEXITCODE)." }
}

foreach ($needed in 'web', 'api', 'jobs', 'efbundle.exe', 'VERSION.txt') {
    if (-not (Test-Path (Join-Path $Release $needed))) { throw "The release folder is missing '$needed'. Build it with deploy\Publish-Release.ps1." }
}
if (-not $env:ConnectionStrings__DefaultConnection) { throw 'Set ConnectionStrings__DefaultConnection in this session first (see deploy\iis-setup.md).' }

if (-not $PSCmdlet.ShouldProcess("$Environment ($Database on $Server)", "deploy release $version")) { return }

Step "1. backup $Database to $backup"
New-Item -ItemType Directory -Force -Path $BackupFolder | Out-Null
Invoke-Sql "BACKUP DATABASE [$Database] TO DISK = N'$backup' WITH COMPRESSION, CHECKSUM, STATS = 10"
Invoke-Sql "RESTORE VERIFYONLY FROM DISK = N'$backup' WITH CHECKSUM"

Step '2. sites offline, jobs stopped'
Set-Offline $WebPath $true
Set-Offline $ApiPath $true
Stop-Service $JobsService -ErrorAction SilentlyContinue

Step "3. keep the current files in $snapshot"
foreach ($pair in @(@('web', $WebPath), @('api', $ApiPath), @('jobs', $JobsPath))) {
    if (Test-Path $pair[1]) { robocopy $pair[1] (Join-Path $snapshot $pair[0]) /MIR /XD logs /NFL /NDL /NJH /NJS /NP | Out-Null }
}

Step '4. migrations'
& (Join-Path $Release 'efbundle.exe') --connection $env:ConnectionStrings__DefaultConnection
if ($LASTEXITCODE -ne 0) {
    Write-Host "THE MIGRATION FAILED. Nothing was replaced; the sites stay OFFLINE. The database may be partly migrated. Backup: $backup. Follow deploy\rollback.md section 2." -ForegroundColor Red
    exit 2
}

Step '5. new files, sites back, jobs started'
Copy-Site (Join-Path $Release 'web') $WebPath
Copy-Site (Join-Path $Release 'api') $ApiPath
Copy-Site (Join-Path $Release 'jobs') $JobsPath
Set-Offline $WebPath $false
Set-Offline $ApiPath $false
Start-Service $JobsService -ErrorAction SilentlyContinue

Step '6. is it ready?'
if ((Wait-Ready $WebUrl) -and (Wait-Ready $ApiUrl)) {
    Write-Host "Release $version is live on $Environment. Backup kept: $backup. Previous files kept: $snapshot." -ForegroundColor Green
    exit 0
}

Write-Host 'THE SITES DID NOT BECOME READY. Putting the previous files back and leaving the sites OFFLINE.' -ForegroundColor Red
Stop-Service $JobsService -ErrorAction SilentlyContinue
Set-Offline $WebPath $true
Set-Offline $ApiPath $true
foreach ($pair in @(@('web', $WebPath), @('api', $ApiPath), @('jobs', $JobsPath))) {
    if (Test-Path (Join-Path $snapshot $pair[0])) { Copy-Site (Join-Path $snapshot $pair[0]) $pair[1] }
}
Write-Host "Files are back to the previous release. The database is at the NEW schema: decide with deploy\rollback.md section 3 (restore $backup, or fix forward). Remove app_offline.htm only after that." -ForegroundColor Yellow
exit 3
