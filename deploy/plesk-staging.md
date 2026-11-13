# Temporary Staging on Plesk (RC-15 shortcut)

Purpose: a throw-away Staging to rehearse the first deploy (RC-15), the rollback (RC-16) and one real Thawani test-mode payment (RC-6) **before** the production server exists. Staging holds test data only. Never put production data or live gateway keys on it.

`iis-setup.md` stays the reference for Production. This file lists what changes when the host is Plesk, and what to check **before paying** for it.

## 1. Check the plan before you buy

The system needs more than a web folder. Ask the provider these questions in writing (or read the plan page) and buy only if every row is "yes".

| # | Need | Why | Plesk shared hosting | Windows VPS / dedicated with Plesk |
|---|---|---|---|---|
| 1 | **Windows** server with IIS (Plesk for Windows) | The deploy scripts, `web.config`, the ASP.NET Core Module and the Jobs service are Windows/IIS | Sometimes | Yes |
| 2 | **.NET 10 Hosting Bundle** installed (not only .NET 8/9) | The projects target `net10.0` | Rarely, and you cannot install it | You install it |
| 3 | **SQL Server** 2019 or later, with a login that owns the staging database | EF Core migrations, filtered indexes, triggers, `DENY` scripts | Often a small MSSQL with limits | Yes (install or use a remote one) |
| 4 | Permission to **run the migration bundle** and the `deploy/*.sql` permission scripts against that database | `Deploy-Release.ps1`, RC-1, RC-4 | Usually no (no `sqlcmd` or `db_owner`) | Yes |
| 5 | A way to run the **Jobs** host: Windows service, or a scheduled task that keeps `Bmp.Jobs.exe` running | Subscription renewal, payment expiry, cleanup | No | Yes (service or scheduled task) |
| 6 | **Environment variables per site** (or a secrets store) | Connection string, JWT and Data Protection settings must not sit in a file in the site folder | Plesk can set them per site, limited | Yes |
| 7 | **Two hostnames with HTTPS** (Web and Api), e.g. `app-staging.<yourdomain>` and `api-staging.<yourdomain>` | The Thawani webhook needs a public HTTPS URL on the Api host | Yes (Let's Encrypt in Plesk) | Yes |
| 8 | Outbound HTTPS to the Thawani test API | Online payment test | Usually yes | Yes |
| 9 | Admin / RDP access to the machine | Rollback rehearsal, scheduled backups, certificate store | No | Yes |

**Recommendation:** a **Windows VPS with Plesk and admin (RDP) access**, 2 vCPU / 4 GB RAM or more, 40 GB disk. Shared Plesk plans normally fail rows 2, 4, 5 and 9, so the rehearsal would not prove anything about Production. A Plesk on **Linux** plan cannot be used: SQL Server and the IIS scripts do not apply.

A month-to-month plan is enough. Cancel it when Production exists.

## 2. What is different from `iis-setup.md`

| Topic | On the Plesk Staging |
|---|---|
| Sites | Create two Plesk subscriptions/domains (Web, Api) and use **Hosting settings > .NET Core** (or add the sites in IIS Manager). The Jobs host runs as a Windows service with `sc.exe create` / `New-Service`, or as a scheduled task "At startup" that runs `Bmp.Jobs.exe` |
| Folders | Keep the release layout of `Deploy-Release.ps1` (`sites\web`, `sites\api`, `sites\jobs`), then point each Plesk site's document root at the matching folder |
| Settings and secrets | Set the variables of `iis-setup.md` section 4 in Plesk (**Domains > site > ASP.NET Core / Environment variables**), or as machine environment variables. **Never** write them into `web.config` or `appsettings*.json`. `SecretScanTests` fails the build if you do |
| HTTPS | Plesk **Let's Encrypt** certificate for each hostname (skip the manual certificate binding step). For `DataProtection:CertificateThumbprint` and `Jwt__CertificateThumbprint` (RC-8, RC-11) install a certificate in **Local Machine > Personal** by RDP; a self-signed one is fine on Staging |
| Database | Create the staging database and a **separate application login** (`db_datareader`, `db_datawriter`, `EXECUTE`; not `db_owner`). Run the migration bundle with a **different, privileged** login. This is exactly the split Production will have |
| Backups | Plesk's own backup is not enough. Register `Backup-Database.ps1` as scheduled tasks as in `iis-setup.md` section 8, so the backup-before-deploy step is really exercised |
| Webhook | Only `/webhooks/{gateway}` of the Api host is public. Register `https://api-staging.<yourdomain>/webhooks/thawani` and the test-mode webhook secret in the Thawani test dashboard (`first-deploy.md` steps 3 and 4) |

## 3. Order of work on the Staging (what closes which checklist item)

1. **RC-14 first, on your own computer.** Move the database password out of `src/Bmp.Web/appsettings*.json` (working copy) into user secrets, **rotate that password**, and make sure the file is not committed:
   `dotnet user-secrets init --project src/Bmp.Web` then `dotnet user-secrets set "ConnectionStrings:DefaultConnection" "<new connection string>" --project src/Bmp.Web`.
2. Provision the VPS and answer section 1; install IIS, the .NET 10 Hosting Bundle, SQL Server, Plesk (`iis-setup.md` sections 1 to 2).
3. `Publish-Release.ps1` on a build machine (runs all tests; a red build produces no release), copy `artifacts\<version>` to the server.
4. `first-deploy.md` steps 1 to 5: permission scripts (**RC-1, RC-4**, `audit-log-permissions.sql`), certificates (**RC-8, RC-11**), webhook route, Thawani test-mode account.
5. `Deploy-Release.ps1` (backup, migrate, copy, health check). This closes **RC-15**.
6. One test-mode payment, one refund and one webhook against the Staging Api. This closes **RC-6**.
7. Deploy a deliberately broken release, roll back, write down the times in `rollback.md`. This closes **RC-16**.
8. Register the scheduled backups and the off-server copy (**RC-17**).
9. Restore the latest backup under another name and run the checks in `backup-restore.md`. This closes **RC-3**.

## 4. What the Staging does not prove

- Production hardware and its exact Windows version, the real certificate chain, and the monitor that watches `/health/ready` (RC-17 on the real server).
- Load. The load test already runs in CI; Staging is for the deploy path.
- The accountant's sign-off (RC-2) and the owner's print preview (RC-13) are people steps and do not depend on any server.

Delete the Staging database and the Thawani test webhook registration when the rehearsal is over.
