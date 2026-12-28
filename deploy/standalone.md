# BMP Standalone: the whole platform in one program, for one machine

For **showing** the platform to a client on a local machine. Not a production deployment: that is the three hosts on IIS
(`iis-setup.md`, `first-deploy.md`).

## What it is

`src/Bmp.Standalone` is one ASP.NET Core program that does what the three production hosts do together:

| In production | In Standalone |
|---|---|
| `Bmp.Web` (screens, cookie sign-in) | the same screens, copied into `Bmp.Standalone` (namespace `Bmp.Web`) |
| `Bmp.Api` (`/api/v1`, webhooks, bearer tokens) | the same endpoints, copied into `Api/` (namespace `Bmp.Api`) |
| `Bmp.Jobs` (Windows service) | the same two workers, copied into `Jobs/`, hosted in the same process |

The business engine (`Bmp.Domain`, `Bmp.Application`, `Bmp.Infrastructure`, `Bmp.Contracts`) is **shared** with production, not copied.
Rules, migrations and permissions therefore cannot drift between the demo and the real thing; only the hosting layer is a copy.

**Keeping the copy in step.** The copied files keep their names and namespaces so a file can be compared with its original
(`Bmp.Web/Pages/...` against `Bmp.Standalone/Pages/...`). A change to a screen or an endpoint in the production hosts has to be
made again here; a change to Domain, Application or Infrastructure arrives by itself.

## How one process serves both worlds (`Program.cs`)

- **Sign-in.** A policy scheme (`BmpSmart`) sends `/api`, `/webhooks` and `/openapi` to the bearer scheme and everything else to the
  Identity cookie, so the screens redirect a stranger to the sign-in page while the API answers `401` as a problem.
- **Headers and errors.** The API side keeps the API's response headers and problem-details errors; the screens keep the strict
  content policy with its nonce and the error page. Both are `UseWhen` branches on the address.
- **Rate limits** apply to the API side only (a page and its files would hit a per-minute limit at once).
- **Jobs.** `OnlinePaymentWorker` and `ApiHousekeepingWorker` are hosted services of the same host. `UseWindowsService` is in place, so the
  same program can later be registered as a Windows service.

## First start (`StandaloneBootstrap`, `StandaloneHost`, `DemoData`)

1. `bmp.settings.json` beside the program (optional) and environment variables supply the settings; variables win.
2. `data\machine-secrets.json` is created once: the token signing key and the passwords of the first accounts. Nothing secret ships in the package.
3. The database is created and migrated (`Database.MigrateAsync`). A connection failure prints a plain message and stops.
4. The platform admin is created (`PlatformAdmin:Email`, default `admin@bmp.local`).
5. **Demo companies** (unless `Standalone:SeedDemoData` is `false`): *Al Noor Trading* (electronics trader) and *Shukr Printing* (شكر مطبوعات, a print shop:
   photocopying by the page, digital, offset and large-format printing, binding and lamination, shirts and mugs, with paper, toner and rolls in stock).
   Each is prepared on its own, so a database that already holds the first gets the second at the next start. Each one is approved, on the Professional plan, one account per role,
   products, customers, suppliers, opening stock, a purchase order, purchase and sales invoices dated over the last weeks (so ageing and the
   dashboard show something), payments, expenses, a transfer and a stock adjustment approved by a second person. Everything goes through the
   application handlers, so the business rules apply. It runs once per company: it does nothing for a company whose owner (`owner@alnoor.demo`, `owner@shukr.demo`) exists.
6. `data\ACCOUNTS.txt` lists the accounts and the generated password.

## Build the package

```powershell
.\deploy\Publish-Standalone.ps1 -Version 1.0.0
```

Runs the tests, publishes `win-x64` self-contained (no .NET needed on the client's machine) and zips the folder
(`artifacts\standalone\BMP-Standalone-<version>-win-x64.zip`). It can also be made from Linux or macOS with the same `dotnet publish` line.
The package holds `Start-BMP.cmd`, `bmp.settings.example.json` and `README.txt` (Arabic and English) beside the program.

## Differences from production, on purpose

- Local mode: plain **HTTP on localhost** (`Auth:SecureCookies=false` by default). Chrome, Edge and Firefox accept this on `localhost`; to reach it from other
  machines set the address in `bmp.settings.json` and use a browser on that network.
- No certificate for Data Protection, no `DENY` permission scripts (`deploy\*-permissions*.sql`): the triggers that make ledgers append-only
  are in the migrations and are in place, but the second guard at the SQL login is not applied.
- The database login is whatever the connection string says (often Windows authentication with full rights), not the limited application login.
- Online payments need internet, a gateway test account and a public webhook address.


## Two modes: Local and Hosted

`Standalone:Mode` (in `bmp.settings.json` or a variable) is `Local` or `Hosted`. When it is not set, running under IIS (the ASP.NET Core Module sets
`APP_POOL_ID`) means `Hosted`. The mode only changes the **defaults**; a value in the settings file or in a variable always wins.

| | Local (a machine in front of the client) | Hosted (a web host, e.g. Plesk on Windows) |
|---|---|---|
| Sign-in cookie | not marked secure (plain HTTP on localhost) | **secure** (`Auth:SecureCookies=true`) |
| API reference `/openapi/v1.json` | on | **off** (`OpenApi:Enabled=false`) |
| Browser opens at start | yes | no |
| Data folder (secrets, logs, attachments, `ACCOUNTS.txt`) | `data\` | `App_Data\` (IIS never serves it) |
| TLS | none, localhost | the host's job (Let's Encrypt in Plesk); `Standalone:Https=true` only for Kestrel with its own certificate |

Behind a proxy that is not IIS in process (nginx, a reverse proxy), set `Forwarded:Enabled=true` and `Forwarded:KnownProxies:0`; the host then believes the
`X-Forwarded-*` headers of those proxies only, as the API host does.

### Hosting under Plesk (Windows)

Every release (tag `v*`) carries two files: `BMP-Setup-<version>.exe` (the Windows installer) and `BMP-Standalone-<version>-win-x64.zip` (this package, the one to upload to the web host).
The zip holds neither `bmp.settings.json` nor `App_Data`, so uploading it over a running site keeps the settings and the data; upload every file, not a part.

`web.config` (in the project and in the package) hosts the program under IIS in process with its own runtime (`Bmp.Standalone.exe`, self-contained);
it needs only the ASP.NET Core Module V2 on the server. The step by step for the person who has the server is `HOSTING-PLESK.txt` inside the package
(Arabic and English): domain and HTTPS, the SQL Server database and its rights, upload, `bmp.settings.json`, application pool, first start, accounts,
protecting the site, updating, resetting.

Things to know when hosting:
- The sign-up page is open: anyone can create an account and a pending business. Protect the site (Plesk *Password-Protected Directories* on `/`, or IP restriction).
- The first start creates the database (EF migrations, including `ALTER DATABASE` for the Arabic collation and `READ_COMMITTED_SNAPSHOT`), so the database user
  must own the database; the first request waits for it (`startupTimeLimit` is 300 s).
- The background jobs live in the web process and run only while the site is awake (set the pool's idle time-out to 0 where the host allows).
- Online payments need a public webhook (`/webhooks/{gateway}`): not compatible with a site behind password protection.
- **Not tested on IIS/Plesk by the author of this change.** What was tested: the same program on Linux (Kestrel) in Hosted mode, the defaults above,
  and the Windows build under Wine up to the migrations.

### New businesses on a single machine: approved at once

A new Activity normally waits for the Platform Administrator (ACT-3). On a machine that runs BMP for one business nobody sits at that screen, so in **Local** mode
(the default, and what the installer sets up) the program approves a new Activity itself and starts its trial, and **a person who signs up gets a ready business
("My business" / "نشاطي") to edit** instead of an empty page. Rename it and fill in its details in Settings.
`Standalone:AutoApproveActivities` (`true`/`false`) overrides the default; in **Hosted** mode it is off, because the sign-up page is open to the internet and approval
stays with the administrator. An Activity that was created before this setting existed stays pending until it is approved once under Platform.

### Sample data for the business you are working in

Settings, at the bottom: **Load sample data** (`/Settings/SampleData`). It fills the current business with sample records for every service, at least twenty of each:
categories, units, branches, warehouses, products and services, customers, suppliers, cash and bank accounts, expense and income categories, opening stock, purchase
orders, supplier invoices and payments, sales invoices and customer receipts, sales and purchase returns, credit notes, expenses and income, transfers, stock adjustments
and stock counts. It goes through the same handlers as the screens, as the signed-in person, so every rule applies (a document that a rule says a second person must approve
stays a draft), and it switches the business to the Professional plan so that every service is available. It runs once per business (a second click is refused), takes
about a minute, and is not offered in Hosted mode. Use it on a trial or demonstration business, not on one that holds real figures.

### Windows service installer (`installer/bmp.iss`)

For a customer machine the package is wrapped as `BMP-Setup-<version>.exe` (Inno Setup 6.3+, built by the *Windows installer* workflow on a
Windows runner; download it from the run's artifact `BMP-Setup`, or from the release when a `v*` tag is pushed). Double-click, answer one page
(SQL Server instance, database name, Windows or SQL sign-in, "allow other machines on the network") and the program:

- is copied to `Program Files\BMP`, with the runtime inside (nothing else to install);
- is registered as the Windows service **`BMP`** (`LocalSystem`, automatic delayed start, restarts itself after a crash) and started: no `cmd`, it
  runs with the machine, before anybody signs in;
- keeps its data in `%ProgramData%\BMP` (`bmp.settings.json`, `data\` with `ACCOUNTS.txt`, logs and secrets), so upgrades and uninstall never touch it;
- adds the Start-menu group **BMP** (the *BMP* icon opens the browser at `http://localhost:5080` once the site answers; data folder; settings; `ACCOUNTS.txt`;
  uninstall) and optionally a desktop icon;
- opens Windows Firewall for TCP 5080 (private and domain profiles) when the network box is ticked, and listens on `0.0.0.0:5080` instead of localhost.

With Windows sign-in the installer grants `NT AUTHORITY\SYSTEM` the `dbcreator` right through `sqlcmd` (best effort; if `sqlcmd` is missing, do it
once by hand or choose a SQL login). With a SQL login the password is written to `bmp.settings.json`, whose rights are then limited to Administrators and SYSTEM.

Silent install: `BMP-Setup-x.y.z.exe /VERYSILENT /SERVER=.\SQLEXPRESS /DATABASE=BMP /AUTH=windows /NETWORK=1`
(or `/AUTH=sql /SQLUSER=... /SQLPASSWORD=...`).

Everyday commands (administrator PowerShell): `Restart-Service BMP`, `Get-Service BMP`, logs in `%ProgramData%\BMP\data\logs`. If the database is not
ready (SQL Server still starting after a reboot) the service keeps retrying every 10 s and starts listening once the migrations are done; the
reason of a fatal configuration error is written to `%ProgramData%\BMP\data\startup-error.txt`.

Upgrading = run the new setup over the old one (it stops the service, replaces the files, keeps the settings, starts the service). Uninstall removes the
service, the program and the firewall rule and keeps `%ProgramData%\BMP` (delete it by hand to drop the settings; the database is never dropped).

The workflow installs the setup silently on the runner, then checks the service (running, delayed start, restart-on-failure), the files, the Start-menu
shortcut, the firewall rule, `/health/ready`, the login page, an upgrade that keeps the settings, and the uninstall.

## Backups inside the program (platform admin)

**Platform → Backups** makes a zip of every table and every attached file, keeps it in `<data folder>\backups` (`App_Data\backups` when hosted), lets the
platform admin download, delete and **restore** it, and a worker makes one daily copy (the last 14 are kept; `Backup:Daily=false` turns it off,
`Backup:KeepDaily` and `Backup:Directory` change it). It reads and writes through the program's own database login, so it works on a shared host where
SQL Server's own `BACKUP DATABASE` writes on a disk nobody can reach.

Restoring needs the same program version as the backup, makes a copy of the current data first (`...-before-restore.zip`), replaces every row in one
transaction (the append-only triggers and the foreign keys are off only inside it and checked again before it commits, so a damaged file changes nothing)
and puts the files back. Do it when nobody is working. The copies sit on the same disk as the data: download one now and then and keep it somewhere else.
`web.config` lets the restore page take an upload of up to 1 GB; a host that locks that setting needs the file copied into the backups folder and restored from the list.

## Tests

`tests/Bmp.Standalone.Tests` starts the real host on a throw-away database (`BMP_TEST_SQL` or the local default instance) and checks that the
screens, the API and the jobs live together: Arabic texts are found, a stranger is redirected on a screen and gets `401` on the API, each
side keeps its headers, cookie sign-in works on the screens, tokens work on the API, each role sees what it may see, the two jobs are registered.
