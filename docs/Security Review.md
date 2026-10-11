# Security review (plan phase 12)

Date: 2026-10-11. Scope: Web, Api, Jobs and the database as built through phase 11. Method: OWASP Top 10 (2021) walk-through, a secret scan, a dependency audit, and penetration-style attempts through the public API. What can be a test is a test; the rest is listed with its owner.

## Result in one table

| OWASP | Area | State | Evidence |
|---|---|---|---|
| A01 Broken access control | Permissions, modules, tenants, branches | Held | `PermissionMatrixTests` (every handler, every role), `ApiTests` endpoint matrix, three new penetration tests (another business's ids, forged tenant fields, tampered tokens), `TenantIsolationTests`, `CompositeForeignKeyTests`, `AllowlistTests` (filter bypass only where named) |
| A02 Cryptographic failures | Passwords, tokens, gateway secrets, cookies | Held, one change | Identity hashing; JWT RS256 with a machine-store certificate in production; gateway secrets encrypted with Data Protection and never shown or audited (`OnlinePaymentTests`); the sign-in cookie is now always `Secure` (`Auth:SecureCookies`, default on) |
| A03 Injection | SQL, HTML, formulas | Held | EF Core parameters everywhere; raw SQL only in the allowlist (`AllowlistTests`); Razor encodes output; the Excel export guards formulas (`ReportTests.Report_tables_keep_numbers_dates_and_text_apart_and_the_workbook_guards_formulas`) |
| A04 Insecure design | Money, stock, numbering | Held | Gapless numbering and idempotency keys under parallel load; over-allocation refused by the database; append-only ledgers (triggers plus permission scripts) |
| A05 Security misconfiguration | Headers, errors, defaults | Fixed in this phase | Web: content policy with a per-request nonce, no framing, no sniffing, referrer policy (`SecurityHeaderTests`); Api: nosniff, no-store, no-referrer, content policy (`ApiTests.Every_response_is_marked_nosniff_unframed_and_uncached`); the developer exception page and OpenAPI stay off in production |
| A06 Vulnerable components | NuGet packages | Clean today | `dotnet list package --vulnerable --include-transitive`: no package with a known vulnerability in any of the 12 projects. Run it again before each release (RC-14) |
| A07 Identification and authentication | Sign-in, lockout, tokens | Held | Lockout after 5 failures for 15 minutes in both hosts; one answer for unknown user and wrong password; refresh tokens rotate and reuse revokes the chain; password policy of 10 characters with a digit, lower and upper case |
| A08 Software and data integrity | Webhooks, ledgers, migrations | Held, one change | Webhook signature and provider confirmation; ledgers append-only; the **audit log is now append-only too** (trigger in the migrations, `MigrationTests`, and `deploy/audit-log-permissions.sql`, rule AUD-1) |
| A09 Logging and monitoring | Audit and alerts | Held | Audit entry for every state change (`AuditCoverageTests`), the nightly stock reconciliation raises an alert, webhook events are kept |
| A10 Server-side request forgery | Outgoing calls | Held | The only outgoing calls go to the configured payment provider; return addresses must be complete web addresses; the checkout address is the provider's answer, never a user value |
| CSRF | Web forms | Held | Razor Pages anti-forgery on every POST, including the language button; the Api uses bearer tokens, not cookies |
| Open redirect | Sign-in and language button | Held | `Url.IsLocalUrl` before `LocalRedirect` |
| Secrets in the repository | Settings files | Fixed, owner action | `SecretScanTests` fails when a committed settings file holds a password, key or token. **The working copy of `src/Bmp.Web/appsettings*.json` on the owner's machine held a real database password (uncommitted). Move it to user secrets and rotate it; see RC-14** |

## Findings and what was done

1. **Audit log could be changed by anyone with table rights** (AUD-1 said it must not). Added trigger `audit.TR_AuditLog_AppendOnly` and the second guard `deploy/audit-log-permissions.sql`.
2. **Browser-side hardening was missing** (no content policy, framing allowed). Added the headers above; the two inline scripts carry a nonce and the three inline event handlers became data attributes in `site.js`.
3. **Sign-in cookie was `SameAsRequest`**: behind a proxy that speaks plain HTTP to the app it could travel without `Secure`. Now always `Secure`.
4. **A credential sat in a tracked settings file in a working copy** (not committed). Guard test added; the owner moves it to user secrets.
5. **Monthly invoice limit was defined but never enforced** (PLN-9). Enforced when an invoice is issued (`InvoiceMonthLimitCounter`).

## Left, with a reason

- Web sign-in has lockout but no per-address rate limit (the Api has one). Low risk behind lockout; add with the IIS rate rules in phase 13.
- Dependency updates are checked by hand. Automate in the build server when there is one.
- The 30-day refresh token is stored hashed; a stolen device with a live token is exposed until it is used or revoked. Normal for this design; revocation exists (`logout`).
- No web application firewall in front of IIS yet (phase 13).

## How to repeat

```
dotnet list package --vulnerable --include-transitive
dotnet test tests/Bmp.Architecture.Tests
dotnet test tests/Bmp.Integration.Tests --filter "FullyQualifiedName~ApiTests"
```
