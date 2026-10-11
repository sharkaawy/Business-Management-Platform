<#
.SYNOPSIS
  Puts the previous release back: its files, and optionally the database as it was before the deploy.

.DESCRIPTION
  Files only (the usual case, when the new release has a fault but the data is fine and the old code can run on the new schema):
    deploy\Rollback-Release.ps1 -Snapshot D:\BMP\backups\files-pre-1.0.0-20261011-101500
  Files and database (the new schema cannot be used by the old code, or the data is wrong): add -RestoreDatabase -Backup <the .bak>
  The database restore REPLACES the current database and throws away everything entered since that backup. It asks first.
  See deploy\rollback.md for when to use which.
#>
[CmdletBinding(SupportsShouldProcess, ConfirmImpact = 'High')]
param(
    [Parameter(Mandatory)] [string] $Snapshot,
    [string] $WebPath = 'D:\BMP\sites\web',
    [string] $ApiPath = 'D:\BMP\sites\api',
    [string] $JobsPath = 'D:\BMP\sites\jobs',
    [string] $JobsService = 'BMP Jobs',
    [switch] $RestoreDatabase,
    [string] $Backup,
    [string] $Server,
    [string] $Database
)

$ErrorActionPreference = 'Stop'
if ($RestoreDatabase -and (-not $Backup -or -not $Server -or -not $Database)) { throw '-RestoreDatabase needs -Backup, -Server and -Database.' }
foreach ($part in 'web', 'api', 'jobs') { if (-not (Test-Path (Join-Path $Snapshot $part))) { throw "The snapshot has no '$part' folder." } }

Stop-Service $JobsService -ErrorAction SilentlyContinue
foreach ($path in $WebPath, $ApiPath) { '<html><body><h1>Restoring the previous version.</h1></body></html>' | Set-Content (Join-Path $path 'app_offline.htm') }

foreach ($pair in @(@('web', $WebPath), @('api', $ApiPath), @('jobs', $JobsPath))) {
    robocopy (Join-Path $Snapshot $pair[0]) $pair[1] /MIR /XD logs /XF app_offline.htm /NFL /NDL /NJH /NJS /NP | Out-Null
    if ($LASTEXITCODE -ge 8) { throw "Putting back $($pair[0]) failed (robocopy $LASTEXITCODE)." }
}

if ($RestoreDatabase -and $PSCmdlet.ShouldProcess("$Database on $Server", "REPLACE the database with $Backup")) {
    sqlcmd -S $Server -E -b -Q "RESTORE VERIFYONLY FROM DISK = N'$Backup' WITH CHECKSUM"
    if ($LASTEXITCODE -ne 0) { throw 'The backup does not verify. Nothing was restored.' }
    sqlcmd -S $Server -E -b -Q "ALTER DATABASE [$Database] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; RESTORE DATABASE [$Database] FROM DISK = N'$Backup' WITH REPLACE, CHECKSUM, STATS = 10; ALTER DATABASE [$Database] SET MULTI_USER;"
    if ($LASTEXITCODE -ne 0) { throw 'The restore failed. The database may be in single-user mode: see deploy\rollback.md.' }
    Write-Host 'Database restored. Run the three permission scripts again if the login was recreated (deploy\first-deploy.md step 1).' -ForegroundColor Yellow
}

foreach ($path in $WebPath, $ApiPath) { Remove-Item (Join-Path $path 'app_offline.htm') -ErrorAction SilentlyContinue }
Start-Service $JobsService -ErrorAction SilentlyContinue
Write-Host 'The previous release is back. Check /health/ready of both sites.' -ForegroundColor Green
