# First deploy runbook (RC-1, RC-4, RC-6, RC-8)

The server itself (IIS, pools, HTTPS, environment variables, logs, backups) is `iis-setup.md`; do that first. The audit log's second guard (RC-14) is `audit-log-permissions.sql`, run with the two scripts in step 1.

Run once per environment, in this order, by the person who owns the database and the server. Nothing here changes code. Each step says how to check it worked.

## 1. Database permissions (RC-1, RC-4)

The application's login must never be able to change a ledger row. The migrations already create triggers that refuse it; these scripts add the second guard.

```bash
sqlcmd -S <server> -d <database> -v AppUser="<application database user>" -i deploy/stock-ledger-permissions.sql
sqlcmd -S <server> -d <database> -v AppUser="<application database user>" -i deploy/ledger-permissions-finance.sql
sqlcmd -S <server> -d <database> -v AppUser="<application database user>" -i deploy/audit-log-permissions.sql
```

Check: each script ends with a query. The stock script must list `DENY` for `UPDATE` and `DELETE`; the finance script must list four lines (`UPDATE` and `DELETE` on `AccountTransaction` and on `PaymentAllocation`), all `DENY`.
Re-running is safe.

## 2. Data Protection certificate (RC-8)

Gateway secrets are encrypted with keys kept in `ops.DataProtectionKeys`. Without a certificate those keys sit in the database in the clear, so anyone with a database backup could read them. With a certificate the key ring itself is encrypted.

1. Create or import a certificate in the **Local Machine > Personal** store of every server that runs Web, Api or Jobs (the same certificate on all of them, with its private key). For a self-signed one, from an elevated PowerShell:

   ```powershell
   $cert = New-SelfSignedCertificate -Subject "CN=BMP Data Protection" -CertStoreLocation Cert:\LocalMachine\My -KeyExportPolicy Exportable -NotAfter (Get-Date).AddYears(5)
   $cert.Thumbprint
   ```

   Export it with its private key (Export-PfxCertificate) and import it on the other servers.
2. Give the identity of each application pool and of the Jobs service **read** access to the private key (certlm.msc > the certificate > All Tasks > Manage Private Keys).
3. Set the thumbprint as an environment variable on each host: `DataProtection__CertificateThumbprint=<thumbprint>`.
4. Back the certificate up where the database backups are *not*. Losing it makes every stored gateway secret unreadable; the owners would have to enter them again.

Check: start Web, save a gateway setting, restart Web, and open "Online payments" again: it must still say the secrets are saved. A host without the certificate must refuse to start with "The Data Protection certificate was not found".

## 3. The webhook route (RC-8)

Only one route of the Api host is meant for the internet: `POST /webhooks/{gateway}` (for Thawani: `/webhooks/thawani`).

1. Publish the Api host behind HTTPS.
2. In the reverse proxy or firewall, allow from the internet **only** `/webhooks/*` (and `/health/live` if the monitor needs it). Everything else stays internal.
3. Ask each owner to enter, in their own Thawani dashboard, the webhook address `https://<api host>/webhooks/thawani` and a webhook secret, and to enter the same secret on the "Online payments" page.
4. Add rate limiting in front of the route when the proxy supports it (backlog B-15).

Check: a request with no signature must answer `400`, and `GET /webhooks/thawani` must answer `405`.

## 4. The Thawani adapter against the real service (RC-6)

Done with a test-mode account (the "Test" mode on the "Online payments" page), before any live key is used.

0. On the "Online payments" page set **Return hosts** to this system's own host (the page shows it). Without it the payment is refused (CN-015).
1. Pay one small invoice online. Confirm: the customer is sent to Thawani and back, the invoice becomes paid, one payment exists with method Online.
2. Look at what Thawani actually sent to the webhook (the `PaymentWebhookEvent` row keeps the masked payload and the verdict). Confirm the event was `Processed` and not `Rejected` with "Invalid signature". If it is rejected for the signature, the signing scheme in `ThawaniProvider.Sign` and `VerifyWebhook` needs adjusting (they are the only place that knows it).
3. Refund part of that payment from the "Online payment" page. Confirm Thawani shows the refund and the local refund appears only after it.
4. Pay and abandon a second checkout. After 24 hours (or by lowering the expiry in a test database) confirm the job marks it `Expired`.

## 5. The API host (RC-11)

1. **Signing certificate.** Create or import a second certificate (not the Data Protection one) in **Local Machine > Personal** on the API server, with an RSA key of 2048 bits or more, and give the API's identity read access to its private key. Set `Jwt__CertificateThumbprint=<thumbprint>`. Without it the API refuses to start in Production. Back the certificate up: replacing it signs every user out (they sign in again), nothing more.
2. **Issuer and audience** default to `bmp` and `bmp-api`; change `Jwt__Issuer` and `Jwt__Audience` only if the apps are told the same.
3. **Behind a proxy.** Set `Forwarded__Enabled=true` and `Forwarded__KnownProxies__0=<the proxy's address>`. Leave it off when the API is reached directly. Check: from outside, a request with a made-up `X-Forwarded-For` must still be rate limited by its real address.
4. **Rate limits** (`RateLimits__PerMinute`, `RateLimits__AuthPerMinute`, `RateLimits__WebhookPerMinute`) default to 240, 10 and 120. Raise them only with a reason.
5. **Jobs host** runs the daily housekeeping (idempotency keys, old refresh tokens) and the online payment job; check its log once after the first day.

Check: `POST /api/v1/auth/token` with a wrong password answers `401` with `"code":"AUTH-1"`; with the right one it answers `200` and the access token opens `GET /api/v1/me`; an unauthenticated `GET /api/v1/me` answers `401` as a problem with a `traceId`.
