# Release checklist

Items that cannot be closed in code. Each one is owned by a person and checked off before the release it names.

| # | Item | Needed before | Owner | Status |
|---|---|---|---|---|
| RC-1 | Run `deploy/stock-ledger-permissions.sql` on every environment with the application's database user (second guard for STK-3; the trigger is the first) | First deploy (Phase 13) | DBA / developer | Open |
| RC-2 | Accountant signs off the golden files and the review sheet from task 6.7 | Beta (after Phase 9) | Accountant | Open |
| RC-3 | Rehearse restore from backup before the first migration bundle runs in production (R27) | v1.0 (Phase 13) | Developer | Runbook ready (`deploy/backup-restore.md`); the drill is run by a person before the first production migration |
| RC-4 | Run `deploy/ledger-permissions-finance.sql` on every environment with the application's database user (second guard for the cash book and payment allocations; the triggers are the first) | First deploy (Phase 13) | DBA / developer | Runbook ready (deploy/first-deploy.md, step 1); run at first deploy |
| RC-5 | Owner approves CN-006 (payments, refunds, voids, expenses, income, invoice status) | Gate G5 | Owner | Done 2026-10-09 |
| RC-6 | Check the Thawani adapter (`ThawaniProvider`: field names, amounts in baisa, webhook signature scheme, refund call) against the current Thawani documentation and one real test-mode payment, refund and webhook | Before any live gateway (Phase 13) | Developer | Partly done 2026-10-09: checked against a working integration; the real test-mode payment is left (deploy/first-deploy.md, step 4) |
| RC-7 | Owner approves CN-007 (online payments) | Gate G5 | Owner | Done 2026-10-09 |
| RC-8 | Production: set `DataProtection:CertificateThumbprint` so the key ring is encrypted at rest, expose only `/webhooks/{gateway}` of the Api host to the internet, and register that URL and the webhook secret in each owner's Thawani dashboard | First deploy (Phase 13) | DBA / developer | Runbook ready (deploy/first-deploy.md, steps 2 and 3); run at first deploy |
| RC-9 | Owner approves CN-008 (reports) and confirms the accrual basis of the tax report (by document date) with the accountant | Beta (after Phase 9) | Owner / accountant | Open |
| RC-10 | Owner approves CN-009 (API) | Before an app uses the API (Phase 11) | Owner | Open |
| RC-11 | Production API: a JWT signing certificate in the machine store (`Jwt__CertificateThumbprint`), `Forwarded__Enabled` with `Forwarded__KnownProxies` when behind a proxy, and `OpenApi__Enabled` left off unless the document should be public | First deploy (Phase 13) | DBA / developer | Runbook ready (deploy/first-deploy.md, step 5) |
| RC-12 | Owner approves CN-010 (localization and UI) and a native Arabic reader checks the Arabic texts (the first translation was written by the developer) | Beta | Owner | Done 2026-10-11: the owner approved the Arabic texts as they are (CN-010 approved 2026-10-09; developer second pass 2026-10-11). Corrections after use go through `docs/Arabic Review Sheet.csv` |
| RC-13 | Visual check of every print template in Arabic and English (`docs/UI Checklist.md`, R21) | Phase 12 | Developer / owner | Developer's visual check done 2026-10-11 for the two print templates that exist (sales invoice in Arabic and English, and the tax report page in Arabic): layout mirrors, columns follow reading order, amounts have three decimals, dates now `yyyy-MM-dd` on the invoice. The owner's own look in the browser's print preview and a PDF is still open |
| RC-14 | Owner approves CN-011; moves the database password out of `src/Bmp.Web/appsettings*.json` (working copy, not committed) into user secrets and rotates it; runs `deploy/audit-log-permissions.sql` at first deploy; repeats `dotnet list package --vulnerable --include-transitive` before each release | Before the first push of that file, and Phase 13 | Owner / developer | Open |
| RC-15 | Owner approves CN-012; builds the Staging server as `deploy/iis-setup.md` says and runs the first deploy there with `Deploy-Release.ps1` | Before Production | Owner / developer | Open |
| RC-16 | Rehearse the rollback once on Staging with a deliberately broken release (`deploy/rollback.md`), and write the times in its log | Before the first production release | Developer | Open |
| RC-17 | Register the three scheduled backup tasks on Production (`deploy/iis-setup.md` section 8), copy the backup folder off the server daily, and point the monitor at `/health/ready` of both sites | First deploy | DBA / developer | Open |
| RC-18 | Owner approves CN-013 (exemption reason on sales invoice lines) and answers its open question (old invoices issued without a reason). The Arabic wording on the print was confirmed 2026-11-13 | Before the next release | Owner | Open |
| RC-19 | Owner approves CN-014 (the rest of the API surface) before an app is built on it, together with CN-009 (RC-10) | Before MAUI starts (Phase 14) | Owner | Open |
| RC-20 | Owner approves CN-015 and, for every business that pays online, lists its return hosts on the gateway page before the release (online payment is closed until then) | Before the release that contains it | Owner | Open |

## Design notes carried into later phases

- **Branch scope (BRN-4)** is a query filter on branch-scoped documents and stock movements, and on balances and valuations through their warehouse.
  Document *lines* have no branch of their own and are read through their header; a new report must start from the header or the warehouse, not from a line table.
- **Document numbers** for adjustments, counts, transfers, orders and returns come from an Activity-wide sequence, because `Number` is unique per Activity.
  Invoices and credit notes number per branch and series (BRN-7, NUM-2).
