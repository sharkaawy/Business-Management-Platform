# IIS setup (plan phase 13)

For the person who owns the server. Do it first on **Staging**, then repeat on **Production**. Staging is a copy of production in shape: same Windows version, same IIS features, same certificates process, its own database. Nothing here is done by the application.

Order for a new environment: this file (sections 1 to 8), then `first-deploy.md` (database permissions, certificates, webhook route, Thawani, API), then `Deploy-Release.ps1`.

## 1. The server

| Item | Value |
|---|---|
| Windows Server | 2019 or later, patched |
| IIS features | Web Server, Static Content, Default Document, HTTP Errors, Request Filtering, URL Authorization, HTTP Logging, Request Monitor, Management Tools. Not needed: ASP.NET 4.x, CGI, WebDAV, FTP |
| .NET | **.NET 10 Hosting Bundle** (installs the runtime and the ASP.NET Core Module V2). Install it after IIS, then run `net stop was /y` and `net start w3svc` |
| SQL Server | 2019 or later, on this server or another; the Windows login or SQL login of the application has `db_datareader`, `db_datawriter` and `EXECUTE`, **not** `db_owner` (migrations run with the deploy account, not with the application's) |
| Disk | `D:\BMP\sites` (the three hosts), `D:\BMP\logs`, `D:\BMP\backups` (not on the same disk as the database files) |

## 2. Sites and application pools

One pool and one site per host. Each pool: **No Managed Code**, identity = its own account (a gMSA or `IIS APPPOOL\<name>`), start mode `AlwaysRunning`, idle time-out `0`, "Load User Profile" `False`.

| Host | Site and pool | Folder | Reached from |
|---|---|---|---|
| Web | `BMP Web` | `D:\BMP\sites\web` | the internet (HTTPS) or the company network |
| Api | `BMP Api` | `D:\BMP\sites\api` | apps and, for `/webhooks/*` only, the internet |
| Jobs | Windows service `BMP Jobs` | `D:\BMP\sites\jobs` | nobody (it only talks to the database) |

```powershell
Import-Module WebAdministration
foreach ($name in 'BMP Web', 'BMP Api') {
  New-WebAppPool $name
  Set-ItemProperty "IIS:\AppPools\$name" managedRuntimeVersion ''
  Set-ItemProperty "IIS:\AppPools\$name" startMode AlwaysRunning
  Set-ItemProperty "IIS:\AppPools\$name" processModel.idleTimeout '00:00:00'
}
New-Website 'BMP Web' -PhysicalPath 'D:\BMP\sites\web' -ApplicationPool 'BMP Web' -Port 80 -HostHeader 'erp.example.com'
New-Website 'BMP Api' -PhysicalPath 'D:\BMP\sites\api' -ApplicationPool 'BMP Api' -Port 80 -HostHeader 'api.example.com'
New-Service -Name 'BMP Jobs' -BinaryPathName 'D:\BMP\sites\jobs\Bmp.Jobs.exe' -StartupType Automatic -DisplayName 'BMP Jobs'
```

Give each pool identity **modify** on its own site's `logs` folder and **read** on the site folder; the Jobs service account likewise on `D:\BMP\sites\jobs`. Nothing else.

## 3. HTTPS

1. Install the site certificate in **Local Machine > Personal** and bind it to port 443 of each site (`New-WebBinding -Protocol https -Port 443 -SslFlags 1`; SNI on).
2. Remove the port 80 bindings or leave them only to redirect: the application redirects to HTTPS and sends HSTS by itself.
3. Disable TLS 1.0 and 1.1 and the weak cipher suites at the machine level (IIS Crypto or the registry); test with SSL Labs from outside.
4. The sign-in cookie is always `Secure` (CN-011): the sites must be reached over HTTPS or sign-in will not stick.

## 4. Settings and the secrets store

Settings reach the application as **environment variables of its pool**, never from a file in the site folder. The pool's variables are stored in `applicationHost.config`, which only administrators can read, and are visible to no other pool.

```powershell
$pool = 'BMP Web'
function Set-PoolVariable($pool, $name, $value) {
  & "$env:windir\system32\inetsrv\appcmd.exe" set config -section:system.applicationHost/applicationPools "/+[name='$pool'].environmentVariables.[name='$name',value='$value']" /commit:apphost
}
Set-PoolVariable $pool 'ASPNETCORE_ENVIRONMENT' 'Production'
Set-PoolVariable $pool 'ConnectionStrings__DefaultConnection' 'Server=...;Database=BMP_DB;Integrated Security=True;Encrypt=True'
Set-PoolVariable $pool 'AllowedHosts' 'erp.example.com'
Set-PoolVariable $pool 'DataProtection__CertificateThumbprint' '<thumbprint>'
```

| Variable | Web | Api | Jobs | Meaning |
|---|---|---|---|---|
| `ASPNETCORE_ENVIRONMENT` / `DOTNET_ENVIRONMENT` | Production | Production | Production | Picks `appsettings.Production.json` (logging folder) |
| `ConnectionStrings__DefaultConnection` | yes | yes | yes | Prefer Windows authentication; if a SQL login is unavoidable, the password lives only here |
| `AllowedHosts` | the site's host name | the API's host name | | Rejects other `Host:` headers |
| `DataProtection__CertificateThumbprint` | yes | yes | yes | `first-deploy.md` section 2 |
| `Jwt__CertificateThumbprint` | | yes | | `first-deploy.md` section 5 |
| `Forwarded__Enabled`, `Forwarded__KnownProxies__0` | | when behind a proxy | | `first-deploy.md` section 5 |
| `Logging__File__Path` | optional | optional | optional | Overrides the log folder |

For the Jobs service, set the same variables on the service: `reg add HKLM\SYSTEM\CurrentControlSet\Services\BMP Jobs /v Environment /t REG_MULTI_SZ /d "DOTNET_ENVIRONMENT=Production\0ConnectionStrings__DefaultConnection=...\0DataProtection__CertificateThumbprint=..."`.

Rules: no secret in `appsettings*.json` (the build checks this), none in `web.config`, none in a script's command line; keep the real values in the password vault and give the vault entry to the next administrator.

## 5. Logs

Each host writes a daily file `web-YYYYMMDD.log`, `api-...`, `jobs-...` to the folder in `Logging:File:Path` (`D:\BMP\logs\production`), 30 files kept, 50 MB per file. Passwords, keys, tokens, authorization headers and connection-string credentials are masked before a line is written (CN-012). Give the folder to the log-collection or backup routine; IIS's own request logs go to `D:\BMP\logs\iis`.

## 6. Health checks

| Address | Answers | Use |
|---|---|---|
| `GET /health/live` (Web and Api) | `Healthy` while the process runs | IIS or the load balancer: is it up |
| `GET /health/ready` (Web and Api) | `Healthy` when the database answers and every migration is applied, otherwise `Unhealthy` with HTTP 503 | The deploy script, the monitor, the load balancer's "in rotation" test |

Point the monitor (Uptime Kuma, Zabbix, PRTG, Azure Monitor) at `/health/ready` of both sites every minute and alert on two failures in a row. The Jobs service is monitored as a Windows service (alert when it stops) and by its daily log: `jobs-*.log` must have a line from the last 15 minutes.

## 7. Releases

```powershell
# on the build machine
.\deploy\Publish-Release.ps1 -Version 1.0.0
# copy artifacts\1.0.0 to the server, then, on the server, in a session that has ConnectionStrings__DefaultConnection set:
.\deploy\Deploy-Release.ps1 -Environment Staging -Release D:\Releases\1.0.0 -Server . -Database BMP_DB -WebUrl https://staging-erp.example.com -ApiUrl https://staging-api.example.com
```

The script takes a verified backup first and has no switch to skip it. A release goes to Staging, is checked there (sign in, issue an invoice, pay it, look at the reports and `Stock reconciliation`), and only the same folder goes to Production. See `rollback.md` for going back; rehearse it once on Staging before the first production release (RC-16).

## 8. Scheduled backups

Three tasks, run as an account that is `sysadmin`-free but has `BACKUP DATABASE` and `BACKUP LOG` rights and write access to the backup folder:

```powershell
$run = 'powershell.exe'
$tasks = @(
  @{ Name = 'BMP backup full';  Type = 'Full';         Keep = 30; Trigger = New-ScheduledTaskTrigger -Daily -At 02:00 },
  @{ Name = 'BMP backup diff';  Type = 'Differential'; Keep = 7;  Trigger = New-ScheduledTaskTrigger -Once -At 06:00 -RepetitionInterval (New-TimeSpan -Hours 4) },
  @{ Name = 'BMP backup log';   Type = 'Log';          Keep = 7;  Trigger = New-ScheduledTaskTrigger -Once -At 00:05 -RepetitionInterval (New-TimeSpan -Minutes 15) }
)
foreach ($t in $tasks) {
  $action = New-ScheduledTaskAction -Execute $run -Argument "-NoProfile -File D:\BMP\deploy\Backup-Database.ps1 -Type $($t.Type) -Server . -Database BMP_DB -KeepDays $($t.Keep)"
  Register-ScheduledTask -TaskName $t.Name -Action $action -Trigger $t.Trigger -User 'DOMAIN\svc-bmp-backup' -Password '<from the vault>' -RunLevel Limited
}
```

Copy the backup folder off the server (another machine or cloud storage) at least daily; a backup on the same disk as the database is not a backup. The restore drill is `backup-restore.md`.
