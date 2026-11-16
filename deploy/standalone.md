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
5. **Demo company** (unless `Standalone:SeedDemoData` is `false`): *Al Noor Trading*, approved, on the Professional plan, one account per role,
   products, customers, suppliers, opening stock, a purchase order, purchase and sales invoices dated over the last weeks (so ageing and the
   dashboard show something), payments, expenses, a transfer and a stock adjustment approved by a second person. Everything goes through the
   application handlers, so the business rules apply. It runs once: it does nothing when `owner@alnoor.demo` exists.
6. `data\ACCOUNTS.txt` lists the accounts and the generated password.

## Build the package

```powershell
.\deploy\Publish-Standalone.ps1 -Version 1.0.0
```

Runs the tests, publishes `win-x64` self-contained (no .NET needed on the client's machine) and zips the folder
(`artifacts\standalone\BMP-Standalone-<version>-win-x64.zip`). It can also be made from Linux or macOS with the same `dotnet publish` line.
The package holds `Start-BMP.cmd`, `bmp.settings.example.json` and `README.txt` (Arabic and English) beside the program.

## Differences from production, on purpose

- Plain **HTTP on localhost** (`Auth:SecureCookies=false`). Chrome, Edge and Firefox accept this on `localhost`; to reach it from other
  machines set the address in `bmp.settings.json` and use a browser on that network.
- No certificate for Data Protection, no `DENY` permission scripts (`deploy\*-permissions*.sql`): the triggers that make ledgers append-only
  are in the migrations and are in place, but the second guard at the SQL login is not applied.
- The database login is whatever the connection string says (often Windows authentication with full rights), not the limited application login.
- Online payments need internet, a gateway test account and a public webhook address.

## Tests

`tests/Bmp.Standalone.Tests` starts the real host on a throw-away database (`BMP_TEST_SQL` or the local default instance) and checks that the
screens, the API and the jobs live together: Arabic texts are found, a stranger is redirected on a screen and gets `401` on the API, each
side keeps its headers, cookie sign-in works on the screens, tokens work on the API, each role sees what it may see, the two jobs are registered.
