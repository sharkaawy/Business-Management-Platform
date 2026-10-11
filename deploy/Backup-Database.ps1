<#
.SYNOPSIS
  Scheduled database backup: full, differential or log, verified, with old files removed.

.DESCRIPTION
  Register three Windows scheduled tasks that call this script (deploy\iis-setup.md section 8):
    nightly            -Type Full          -KeepDays 30
    every 4 hours      -Type Differential  -KeepDays 7
    every 15 minutes   -Type Log           -KeepDays 7
  The 15-minute log backup is the 15-minute recovery point objective of deploy\backup-restore.md.
  The database must use the FULL recovery model for log backups.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)] [ValidateSet('Full', 'Differential', 'Log')] [string] $Type,
    [Parameter(Mandatory)] [string] $Server,
    [Parameter(Mandatory)] [string] $Database,
    [string] $BackupFolder = 'D:\BMP\backups',
    [int] $KeepDays = 30
)

$ErrorActionPreference = 'Stop'
$stamp = Get-Date -Format 'yyyyMMdd-HHmmss'
$extension = if ($Type -eq 'Log') { 'trn' } else { 'bak' }
$file = Join-Path $BackupFolder "$Database-$Type-$stamp.$extension"
New-Item -ItemType Directory -Force -Path $BackupFolder | Out-Null

$statement = switch ($Type) {
    'Full' { "BACKUP DATABASE [$Database] TO DISK = N'$file' WITH COMPRESSION, CHECKSUM" }
    'Differential' { "BACKUP DATABASE [$Database] TO DISK = N'$file' WITH DIFFERENTIAL, COMPRESSION, CHECKSUM" }
    'Log' { "BACKUP LOG [$Database] TO DISK = N'$file' WITH COMPRESSION, CHECKSUM" }
}

sqlcmd -S $Server -E -b -Q $statement
if ($LASTEXITCODE -ne 0) { throw "The $Type backup of $Database failed." }
sqlcmd -S $Server -E -b -Q "RESTORE VERIFYONLY FROM DISK = N'$file' WITH CHECKSUM"
if ($LASTEXITCODE -ne 0) { throw "The $Type backup $file did not verify." }

# Remove only this database's own files older than the retention; a full backup is never removed while it is the newest one.
$limit = (Get-Date).AddDays(-$KeepDays)
$newestFull = Get-ChildItem $BackupFolder -Filter "$Database-Full-*.bak" | Sort-Object LastWriteTime -Descending | Select-Object -First 1
Get-ChildItem $BackupFolder -Filter "$Database-$Type-*.$extension" |
    Where-Object { $_.LastWriteTime -lt $limit -and $_.FullName -ne $newestFull.FullName } |
    Remove-Item -Force

Write-Host "$Type backup written and verified: $file"
