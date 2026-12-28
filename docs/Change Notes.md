# Change Notes

Change control per Project Plan §D.3: each change to a frozen decision or Business Rule gets a note, an impact list and a document version bump.

---

## CN-001: Cost precision (amends D7)

| Field | Value |
|---|---|
| Date | 2026-10-04 |
| Status | Approved |
| Changes | Project Plan D7 (v2.0 → v2.1) |
| Source | ERD v2.0, decision E-3 |

**Change.** `UnitCost` and `AverageCost` (stock movements, valuations, document lines, purchase lines, transfers, adjustments) are stored as `decimal(18,6)`. Every amount and total (`TotalCost`, prices, line totals, invoice totals, stock values) stays `decimal(18,3)` and is rounded through `Money`.

**Reason.** A weighted average rounded to 3 dp after every receipt drifts: the error compounds with each `NewAvg = (OldQty×OldAvg + InQty×InCost) / (OldQty + InQty)` (STK-14). Keeping 6 dp on the unit cost, and rounding only when a total is produced, keeps stock value consistent with the ledger (R8).

**Impact.**

| Area | Impact |
|---|---|
| Entities | `StockMovement`, `StockValuation`, `InvoiceItem.UnitCost`, `SalesReturnItem`, `PurchaseInvoiceItem`, `PurchaseOrderItem`, `PurchaseReturnItem`, `StockTransferItem`, `StockAdjustmentItem` |
| Code | `Money` gets a `Cost` companion type (6 dp, no rounding on store); `AverageCostCalculator` works in 6 dp and rounds only `TotalCost` |
| Tests | Cost golden cases (Phase 4.2) include a 1,000-receipt drift test |
| Phases | 1.2 (value types), 4.2 (costing) |

---

## CN-002: Trial starts at approval (amends ACT-2)

| Field | Value |
|---|---|
| Date | 2026-10-04 |
| Status | Approved |
| Changes | Business Rules ACT-2 (v1.0 → v1.0.1) |
| Source | Permissions v1.0, open item O-2 |

**Change.** ACT-2 no longer creates a Trial Subscription at registration. The Trial is created when a Platform Admin approves the Activity, as SUB-2 already said.

**Reason.** ACT-2 and SUB-2 contradicted each other. A pending Activity cannot use transactional modules (ACT-4), so trial days counted during review would be lost.

**Impact.** Activity bootstrap (plan 2.1) seeds no subscription; the approval command creates it in the same transaction. Tests: `ActivityBootstrapTests.NoSubscriptionBeforeApproval`, `ApprovalTests.CreatesTrial`. Phase 2.

---

## CN-003: Stock value is stored, average cost is derived (refines E-10, CN-001)

| Field | Value |
|---|---|
| Date | 2026-10-04 |
| Status | Approved |
| Changes | ERD v2.0 §5.1 `StockValuation` (adds `TotalValue`) |
| Source | Phase 1.2 drift test |

**Change.** `StockValuation` stores `TotalValue money`. Each movement's `TotalCost` (rounded once to 3 dp) is added on In and subtracted on Out. `AverageCost` is recomputed as `TotalValue ÷ Quantity` at 6 dp after each In, and is only used to value the next Out.

**Reason.** A simulation of 1,000 receipts showed that recomputing the average from the previous average (STK-14 as written) accumulates rounding even at 6 dp: the stock value drifted 0.028 OMR from the exact value. Storing the value makes `Σ movement.TotalCost == TotalValue` exact, so the ledger reconciliation (R7) can compare money to the fils, and the STK-14 formula still holds because `OldQty × OldAvg` is `TotalValue`.

**Impact.**

| Area | Impact |
|---|---|
| Entities | `StockValuation.TotalValue` |
| Code | `AverageCostCalculator` (Phase 4.2) works on value, not on the previous average |
| Tests | Phase 4.2: 1,000 receipts/issues keep `TotalValue == Σ TotalCost` exactly; the drift test moves there |
| Rules | STK-14 unchanged in meaning; implementation note only |

---

---

## CN-004: Inventory implementation decisions (interprets STK-12, STK-9, CNT-3, ADJ-2)

| Field | Value |
|---|---|
| Date | 2026-10-06 |
| Status | Proposed (built in Phase 4, awaiting owner approval) |
| Changes | Interpretation of STK-12, STK-9, CNT-3, ADJ-2; no rule text changed |
| Source | Phase 4.1 to 4.8 |

**1. STK-12, receipt after a deficit.** When a balance is negative and a receipt turns it positive, the average restarts at that receipt's cost (the positive portion carries it). `StockValuation.TotalValue` still equals Σ movement costs exactly (CN-003), so the cost difference on the units already issued stays visible in the value instead of being hidden in the average.

**2. STK-9, opening balance.** It posts straight away, with no Submitted/Approved steps, and needs only `Inventory.OpeningBalance`. The permission is Owner-only (Permissions.md), so an approval step would be unreachable unless self-approval were on. The "no other movement" check runs under the valuation lock, so two opening balances posted together cannot both succeed.

**3. CNT-3, count movements.** Count corrections are `StockCountIn/Out` movements that reference the **StockCount**. The differences are only known after posting (CNT-2 reads the live balance under the row lock), so the Count adjustment is written afterwards as the record of the result and links back with `StockCountId`.

**4. Approval of transfers.** A transfer is Draft → Approved → Posted. The ERD lists the Approved state but the rules do not say who approves; the same `Inventory.Approve` and separation of duties (ROL-5) as adjustments apply.

**Impact.** No schema or rule-text change. If any item is rejected, the code in `AverageCostCalculator`, `PostOpeningBalanceHandler`, `ApproveCountHandler` or `StockTransfer` changes and its tests move with it.

## CN-005: Sales implementation decisions (interprets INV-8, RET-3, RET-4, RET-5, MST-2)

| Field | Value |
|---|---|
| Date | 2026-10-07 |
| Status | Proposed (built in Phase 6, awaiting owner approval) |
| Changes | Interpretation of INV-8, RET-3, RET-4, RET-5, MST-2; no rule text changed |
| Source | Phase 6.2 to 6.8 |

**1. INV-8, discounts.** The rules say a discount above the role's limit needs `Invoices.Discount`, but no per-role limit is defined. Built as: **any** discount needs `Invoices.Discount`. Selling at a price other than the list price needs `Invoices.EditPrice`. A percentage limit per role would be a later setting.

**2. MST-2, credit limit.** Checked at Issue against the customer's issued balances plus this invoice's total; `Invoices.OverrideCreditLimit` passes it. Drafts are not counted.

**3. RET-4, price adjustment.** A credit note without goods is entered against one invoice line, takes that line's tax rate and is worked out the way the invoice entered prices. Returns and adjustments together cannot exceed the invoice total.

**4. RET-5, customer credit.** A ledger of entries (earned, applied, refunded); the balance is derived. Applying credit and posting a return both touch the customer row so two uses of the same credit cannot both succeed. Refunding credit as a payment waits for Phase 7.

**5. Invoice print.** HTML laid out for paper in Arabic or English; PDF is made with the browser's Print. A server-side PDF library (R21) is not chosen yet.

**Impact.** No schema or rule-text change beyond the tables built. Findings of the G4 load test: concurrent issues collided on the settings row when locking `PricesIncludeTax`; fixed by setting the lock in the database only while still open.

## CN-006: Payments and finance implementation decisions (interprets PAY-1..9, INV-10, TAX-10)

| Field | Value |
|---|---|
| Date | 2026-10-09 |
| Status | Approved by the owner, 2026-10-09 |
| Changes | Interpretation of PAY-2, PAY-5, PAY-6, PAY-7, PAY-8, INV-10, TAX-10; no rule text changed |
| Source | Phase 7.1 to 7.6 |

**1. PAY-6, over-payment.** An allocation can only be made to an invoice of the payment's own party, and only to an issued (sales) or posted (purchase) invoice. What is not allocated stays on the payment (`Unallocated = Amount - Allocated - Refunded`) and is allocated later with `AllocatePayment`. It is **not** copied into the customer credit ledger (RET-5), so the two are never double counted. A combined customer/supplier credit view is a follow-up.

**2. PAY-5, cheques.** A cheque is `Pending` and has no effect on any balance or account until cleared (`ClearCheque`); a bounced cheque becomes `Failed`. Online payments cannot be entered by staff (Phase 8). `Payments.Allocate` is the permission for clearing, because clearing is a back-office step and the Cashier role does not hold it.

**3. PAY-7, PAY-8, reversal.** A refund is its own payment in the opposite direction, linked to the original. It comes out of the unallocated part first; when more is asked, the newest allocations are reversed whole (append-only, one negative entry each) and the difference is allocated again as a new entry, so the invoice owes again. A void reverses the whole payment, needs a reason, and is refused once anything was refunded or for a pending cheque. A void posts the opposite movement to the account and does not create a counter payment.

**4. INV-10, invoice status.** Sales invoices store `Issued`, `PartiallyPaid` and `Paid` as the Business Rules §7.1 describe, kept by payment posting, reversal, returns, credit notes and applied credit (`Paid` when the balance is 0, `PartiallyPaid` when `PaidAmount > 0`). Overdue stays derived. **Purchase invoices keep `Posted` only**: the rules define no payment states for them, and the balance already shows what is owed.

**5. TAX-10, expenses and income.** One shared base class for the two documents. The amount is entered before tax; the tax comes from the chosen tax at the document date (TAX-7), is stored with the document and is input tax on expenses, output tax on income. A draft moves nothing; posting takes a gapless number (`EXP-`, `INC-`) as its last step and moves the account in the same transaction. A posted document is never edited; a void needs a reason and posts the opposite movement.

**6. Accounts.** One `FinancialAccount` table for cash and bank (ERD E-11). Cash payments need a cash account; bank, card and cheque need a bank account (PAY-2). Both account movements and allocations are append-only, enforced by database triggers (they exist only in a database built from the migrations).

**7. Reports (7.6).** Ageing buckets today's open balances by days past the due date (not due, 1-30, 31-60, 61-90, over 90); it is not a historical "as of" report. The cash book shows the balance brought forward and a running balance per line. Both need `Reports.Finance`.

**Impact.** New tables `finance.FinancialAccount`, `AccountTransaction`, `Payment`, `PaymentAllocation`, `ExpenseCategory`, `IncomeCategory`, `Expense`, `Income`; new CHECK constraints for the PAY-6 and PAY-8 caps (R22). `SalesInvoiceStatus` gains two values (stored as text, no schema change). If any item is rejected, the matching code in `Payment`, `CashDocument`, `SalesInvoice` or the finance handlers changes and its tests move with it.

## CN-007: Online payment implementation decisions (interprets OPY-1..8, R22..R26)

| Field | Value |
|---|---|
| Date | 2026-10-09 |
| Status | Approved by the owner, 2026-10-09 |
| Changes | Interpretation of OPY-1, OPY-3, OPY-4, OPY-5, OPY-6, OPY-7, OPY-8; no rule text changed |
| Source | Phase 8.1 to 8.6 |

**1. OPY-1, who enters the gateway.** Each Activity's owner enters its own Thawani credentials (`ActivityPaymentGateway`, permission `OnlinePayments.ManageGateway`, Owner only). The secret key and the webhook secret are write-only: stored with ASP.NET Core Data Protection using one purpose per Activity, never returned, never in an audit value or a log. A blank field on a later save keeps the stored secret. The key ring is in the database (`ops.DataProtectionKeys`) so Web, Api and Jobs share it; a certificate can protect it by setting `DataProtection:CertificateThumbprint` (to be configured per environment, see RC-8).

**2. OPY-3, OPY-4, order of checks.** A webhook is handled in this order: parse, find the owning transaction by our `Reference`, **verify the signature with that Activity's webhook secret, and only then claim the event id** (the unique insert). Claiming first would let a forged delivery take the id of the genuine event and make the real one look like a duplicate. Everything refused (bad signature, unknown reference, unreadable payload) is kept as `Rejected` under an id of its own. A signed event that fails the amount, currency or reference check is also `Rejected`, with the reason.

**3. OPY-5, late and repeated payments.** A confirmed success is applied to a transaction that is pending, and also to one that failed, was cancelled or expired: the provider lets a customer retry inside one session, and a late success is real money. A transaction that already succeeded is never paid twice (unique provider transaction id and unique payment per transaction). If the invoice was settled another way meanwhile, the invoice is allocated only what it still owes and the rest stays on the payment as unallocated credit (PAY-6).

**4. OPY-6, expiry.** After 24 hours (`OnlinePaymentRules.PendingExpiryHours`) the job asks the provider; paid is applied, anything else expires. Idempotent. The Jobs host runs it every 15 minutes (`OnlinePaymentWorker`).

**5. OPY-7, suspended Activity.** The event is stored as `Deferred`, nothing is applied. The job applies it once the Activity is writable again, from the stored payload (the signature was already verified); after 7 days (`DeferredRetentionDays`) it is flagged `ManualReview`.

**6. OPY-8, online refund.** The provider is called first. Only a confirmed refund creates the local refund payment (Online method, posted to the gateway's account) through the same code as a staff refund (PAY-8). A refund the provider fails is kept as `Failed`; one it only accepts stays `Requested` and is not completed here yet (a refund webhook is not handled, see B-14).

**7. Provider adapter.** All Thawani specifics are in `ThawaniProvider` behind `IPaymentProvider`. It was checked on 2026-10-09 against two working integrations (an open-source WooCommerce plugin, and the owner's own ePortal project). They agree on: creating a session (`POST /checkout/session`, header `thawani-api-key`, amounts in baisa, the reply carries `session_id` and `invoice`), reading it (`GET /checkout/session/{id}`, `payment_status` is `paid`, `unpaid` or `cancelled`), the hosted pay address, and the refund call (`POST /refunds` with `payment_id`, `reason` and `amount`). The webhook signature is HMAC-SHA256 in hex over **`{body}-{timestamp}`**, with the headers `Thawani-Signature` and `Thawani-Timestamp` and a 10 minute window; the first version of the adapter had this wrong. A real test-mode payment, refund and webhook are still to be run (RC-6). Because a webhook payload may carry no amount and no payment id, **a webhook is only a hint for a success: the session status is asked from the provider, and what it reports is what is recorded.** A claim that disagrees with the provider about the amount or the currency is rejected, and one the provider does not confirm is held for review (the status check settles it). When a webhook carries no event id, one is derived from the event type, the session and the status, so a redelivery is a duplicate.

**8. Webhook endpoint.** `POST /webhooks/{gateway}` in the Api host: anonymous, body capped at 64 KB, read as raw text, never logged, acts as the system user. It answers 200 for everything it dealt with (including deferred and duplicate), 400 for a rejected delivery and 404 for an unknown gateway.

**Impact.** New tables `finance.ActivityPaymentGateway`, `OnlinePaymentTransaction`, `OnlineRefund`, `PaymentWebhookEvent`, `platform.PaymentGateway` (seeded with Thawani) and `ops.DataProtectionKeys`; one trigger keeps webhook events from being deleted or rewritten; `Payment.OnlinePaymentTransactionId` is filtered unique. One more `IgnoreQueryFilters` caller is allowlisted (`OnlineTransactionLookup`, ids only).

## CN-008: Reports implementation decisions (interprets TAX-10; Plan phase 9, R20)

| Field | Value |
|---|---|
| Date | 2026-10-09 |
| Status | Proposed (built in Phase 9, awaiting owner approval) |
| Changes | Interpretation of TAX-10; no rule text changed |
| Source | Phase 9 |

**1. TAX-10, what the tax report counts.** By document date, inside the period (both ends included), optionally for one branch. **Output tax** = lines of sales invoices that are issued, partly paid or paid (never draft or cancelled) plus posted income. **Input tax** = lines of posted purchase invoices plus posted expenses. A voided expense or income leaves the report. Lines with no tax type (a document entered without a tax) are not in the tax figures. The rows are grouped by tax type and rate; the exempt and zero-rated totals are net amounts. **Adjustments:** credit notes (by issue date) reduce output tax and posted purchase returns reduce input tax, shown as their own lines and not spread over rates, because a price-adjustment credit note does not keep a rate of its own. **Net payable** = (output tax - credit notes) - (input tax - purchase returns); a negative figure is a refund due.

**2. Basis.** The report is by document date, not by payment date (an accrual basis). If the tax authority asks for a cash basis, that is a different report (backlog B-16).

**3. Read model (R20).** Each source is one narrow query that projects the few columns the report needs, then the grouping is done in memory. The number of SQL commands does not depend on how many documents there are, and a test proves it for the tax report, the dashboard, the ageing and the cash book. For very large periods the grouping can move into SQL (B-17).

**4. Dashboard.** Sales this month (invoices, total, tax), what customers owe and how much of it is overdue, what is owed to suppliers, cash and bank balances, online payments waiting, and the top five customers of the month. It needs `Dashboard.View` and respects the member's branch scope through the same query filters as every other read.

**5. Export.** Excel (`.xlsx`) is written with ClosedXML (MIT licence) for the tax report, the ageing and the cash book. Exporting needs `Reports.Export` **and** the permission of the report itself: the export calls the report through its own pipeline, so it is never a way around who may read a report. Text that would be read as a formula (starting with `=`, `+`, `-` or `@`) is stored as text. Every export is audited. **PDF is the browser's Print on the report page** (the same decision as the invoice print, CN-005 item 5); no server-side PDF library is chosen.

**6. Not built.** Reports for sales, purchases and inventory exist as permissions (`Reports.Sales`, `Reports.Purchases`, `Reports.Inventory`) but have no pages yet (B-18); stock reports already exist under Inventory.

**Impact.** No schema change. New package ClosedXML. New handlers: `TaxReportHandler`, `FinanceSnapshotHandler`, `ExportReportHandler`.

## CN-009: API implementation decisions (interprets Architecture §8, AR-20; Plan phase 10)

| Field | Value |
|---|---|
| Date | 2026-10-09 |
| Status | Proposed (built in Phase 10, awaiting owner approval) |
| Changes | Interpretation of Architecture §8; no rule text changed |
| Source | Phase 10 |

**1. Tokens.** `POST /api/v1/auth/token` checks the password with the same lockout as the web sign-in (5 failures, 15 minutes) and gives a JWT access token (15 minutes) and a refresh token (30 days). The refresh token is random, shown once and stored only as a hash (`identity.RefreshToken`). It works **once**: refreshing revokes it and issues the next. Showing a used token again revokes every live token of that user (`AUTH-6`, reuse detection). `POST /auth/refresh` can carry a `businessId` (the field is not called `activityId`: no contract ever carries a field with that name, so a tenant can never be taken from a client by mistake, R3), which switches business after the same membership check as the web (ISO-2); an Activity the user does not belong to answers 404. `POST /auth/logout` revokes a refresh token and always answers 204. Unknown user, disabled user and wrong password give one answer (`AUTH-1`, 401).

**2. Signing.** Production signs with a certificate in `LocalMachine\My` (`Jwt:CertificateThumbprint`, RS256). Development and tests use `Jwt:SigningKey` (at least 32 characters, HS256); without any key, development invents one for the process and production refuses to start. Issuer and audience are checked, lifetime has 30 seconds of skew, and only the configured algorithm is accepted.

**3. Errors.** Every error is `application/problem+json` with the business-rule `code` and a `traceId`: Validation 400 (with `errors`), NotFound 404, Forbidden 403, Conflict 409, Concurrency 409 with `code = CONCURRENCY`, BusinessRule 422, sign-in and refresh failures 401, rate limit 429 with `Retry-After`. A 500 carries the trace id and nothing else. 401, 403, 404 and 405 without a body are turned into problems too.

**4. Versioning.** The version is in the path, `/api/v1`. Additive changes (a new field, a new endpoint) stay in v1; a breaking change gets `/api/v2` next to it, and v1 keeps working until the apps that use it are retired.

**5. Rate limits.** Per user (per address when nobody is signed in) 240 requests a minute; sign-in 10 a minute per address; webhooks 120 a minute per address. All three are settings (`RateLimits`). Behind a proxy the address comes from `X-Forwarded-For` only when `Forwarded:Enabled` is on, and only from the proxies listed in `Forwarded:KnownProxies`, because believing the header from anyone would let a caller choose the address the limits see.

**6. Idempotency.** `Idempotency-Key` (8 to 100 characters of letters, digits and `. _ : -`) is **required** on `POST /sales-invoices/{id}/issue`, `POST /payments/receipts` and `POST /payments/disbursements`. The first request with a key does the work and its answer is kept; the same request again returns that answer with `Idempotent-Replayed: true` and does nothing twice; the same key with another request or operation is 422 (`IDEM-2`); a repeat that arrives while the first still runs is 409 (`IDEM-3`). A request is "the same" when its body and route values hash alike. Answers that could differ next time (a concurrency conflict, a server error) are not kept, so a retry may succeed. Keys live 24 hours (cleanup job). Known edge: if the server dies after the work is done but before the answer is stored, the key stays "in progress" until the cleanup removes it, and a retry in that time is told to wait; the work itself is never done twice.

**7. Paging.** Lists take `page` (from 1) and `pageSize` (default 25, at most 100) and answer `{ items, page, pageSize, totalCount, totalPages, hasNext }`. For now the page is cut from the handler's list in memory (B-19).

**8. What is in v1.** Auth, the signed-in user and their businesses, customers and products (read), sales invoices (list, read, create a draft, issue), payments (list, read, receipt, supplier payment) and the tax report. Request shapes are in `Bmp.Contracts`; responses are still the Application views (moving them to Contracts waits for the MAUI app, B-20). The rest of the handlers get endpoints as the apps need them (B-21).

**9. Authorization.** Each endpoint carries the permission policy of the handler it calls, and the handler checks again. A test lists every endpoint and fails if one has no policy and is not on the short anonymous allowlist; another checks every role against every endpoint with the matrix of `Permissions.md`; a third checks that the endpoint's permission equals the handler's.

**10. OpenAPI.** `/openapi/v1.json`, served in Development or when `OpenApi:Enabled` is on.

**Impact.** New tables `identity.RefreshToken` and `ops.IdempotencyRecord`. New packages: JwtBearer (Api and Infrastructure) and Mvc.Testing (tests). The web sign-in is unchanged (`AddBmpIdentity` is the part of it both hosts share). The Jobs host gains a daily cleanup.

---

## CN-010: Localization and UI decisions (interprets UX-1; Plan phase 11, R19, R21)

| Field | Value |
|---|---|
| Date | 2026-10-09 |
| Status | Approved by the owner 2026-10-09 (the Arabic texts still need a native reader, RC-12) |
| Changes | Interpretation of Architecture §10 (localization); no rule text changed |
| Source | Phase 11 |

**1. Languages.** Arabic and English, in `Resources/SharedResource.resx` (English and the keys) and `SharedResource.ar.resx`. The English text of a screen is its own key, so a page that has no Arabic text yet still reads in English instead of showing a code. The names the Application layer returns (`Errors.*`) are keys with a text in both files.

**2. Which language a request gets.** In this order: the choice made on the language button (cookie `bmp-culture`, one year), the member's saved language (claim `bmp:culture`, "ar-OM" for a new member), the browser's `Accept-Language`, then Arabic. The language button posts to `/Culture` and returns to the page it was pressed on; only a local address is accepted as the way back.

**3. Direction.** The server writes `lang` and `dir` and picks the Bootstrap stylesheet, so the first paint is already right (no script decides it). The old browser-only direction toggle is gone.

**4. Numbers and dates.** One format in both languages (`en-US`, Latin digits, `0.000`, `yyyy-MM-dd`), so an amount typed in an Arabic page parses the same as in an English one and the golden files do not depend on the language. Only text and direction change. Arabic-Indic digits are a display option for later (B-23).

**5. Messages.** A handler returns a key (`Errors.Customers.NotFound`); the view translates it (`@L[...]`). A key with no text is shown as it is, never an exception. An architecture test reads the IL of Domain, Application and Infrastructure and fails when an `Errors.*` key has no English or no Arabic text, when the two files differ in keys, or when a translation drops a `{0}` placeholder. Two families are completed at run time and are listed by hand in the test: the status-change refusals (`Errors.Activities.Cannot*`) and the Identity password codes (`Errors.Auth.*`).

**6. Coverage.** Every Razor page was converted: titles, headings, labels, buttons, table headings, hints, placeholders and the messages the page models set (about 560 texts). Names that come from the data (product, customer, module and role names, permission display names) are not translated yet (B-24), and neither are the status words that come from enums (B-28).

**7. Print.** The print layouts keep their own language switch for the document (Arabic or English), independent of the screen language; the visual check of each print template in both languages is the per-screen checklist (`docs/UI Checklist.md`).

**Impact.** New: `SharedResource` (class and two resource files), `CultureSetup`, the `/Culture` page, `LocalizationTests`. The layout, the dashboard tiles and about 70 views changed. No database change.

---

## CN-011: Hardening decisions (interprets AUD-1, PLN-9, SUB-1, R30; Plan phase 12)

| Field | Value |
|---|---|
| Date | 2026-10-11 |
| Status | Proposed (built in Phase 12, awaiting owner approval) |
| Changes | Three behaviours made to match their rules (AUD-1, PLN-9, secure cookie); two rules recorded as deferred (CFG-1, TAX-3); no rule text changed |
| Source | Phase 12 |

**1. Every rule has a test, or says why not.** `docs/Rules.csv` maps all 172 rules to the tests that prove them: 168 are covered, 2 are not applicable (CFG-3 is a list of fixed decisions, INV-12 says multi-currency is out of scope), and 2 are deferred to the backlog (below). `TraceabilityTests` fails the build on an unmapped rule, on a test name that no longer exists, on a rule the document has and the map lacks, and on a deferred rule whose backlog item is missing. Adding a rule to the document now forces a row and a test.

**2. Two rules are deferred, not met.** CFG-1 (a `PlatformSetting` table with minimum and maximum checks): grace days, trial length and similar are constants in code today (B-29). TAX-3 (an exempt line carries an exemption reason): the reasons exist but no document line stores one, so an exempt sale can be issued without a reason (B-30). Both need an owner decision on when to build them; neither changes money.

**3. The monthly invoice limit is enforced (PLN-9).** `MAX_INVOICES_MONTH` was defined in every plan but nothing counted it. Issuing an invoice now counts the invoices issued in the Activity's calendar month (drafts do not count, cancelled ones do, because they were issued) across all branches, whatever the issuing member's branch scope, and refuses the issue with `PLN-8` / `Errors.Limits.Reached` before a number is spent. Trial 100 a month, the higher plans per the plan table.

**4. The audit log is append-only in the database (AUD-1).** A trigger rejects UPDATE and DELETE on `audit.AuditLog` for everyone; `deploy/audit-log-permissions.sql` denies them to the application user as the second guard, like the stock and cash ledgers. The archive step after an export window never touched audit rows, so nothing else changes.

**5. Browser hardening.** Web answers with a content policy (scripts from the site and from a per-request nonce only, no framing, no plugins), `nosniff`, `X-Frame-Options: DENY`, a referrer policy and a permissions policy. The Api answers with `nosniff`, `no-store`, `no-referrer` and a closed content policy. The three inline event handlers became data attributes handled by `site.js`; the two inline scripts carry the nonce.

**6. The sign-in cookie is always `Secure`.** Before, it followed the request, so behind a proxy that talks plain HTTP to the app it would have been sent unprotected. `Auth:SecureCookies: false` turns it off for plain-HTTP development only.

**7. No credential in a committed settings file.** `SecretScanTests` fails the build when a committed settings file holds a password, key or token. Credentials come from user secrets, environment variables or the machine certificate store. A working copy of `appsettings.json` held a real database password; the owner moves it to user secrets and rotates it (RC-14).

**8. Penetration-style tests through the public API.** Another business's ids, forged tenant fields in the query, headers and body, and tampered, unsigned and foreign-key tokens all fail: 404 for ids, the token's own business for forged fields, 401 for bad tokens. Nothing was created on either side.

**9. N+1 and volume.** One test runs every `List*Handler` that can be built from the database context against a few rows and against many and fails if the number of SQL commands changes (more than 20 handlers, all fixed counts). A load test issues 100 invoices with 8 parallel workers: the numbers are gapless, stock moves once per invoice, and the four reports over that volume answer within 20 seconds.

**10. Backup and restore drill.** `deploy/backup-restore.md` is the runbook (what to back up, the restore under another name, the checks, the point-in-time step, targets of 15 minutes of data and 2 hours to recover). The drill itself is run by a person before the first production migration (RC-3).

**Impact.** One migration (`AuditLogAppendOnly`, a trigger, no table change). New files: `deploy/audit-log-permissions.sql`, `deploy/backup-restore.md`, `docs/Security Review.md`. No change to any contract. Existing databases get the trigger from the migration; the production permission script is run at first deploy (RC-4 list).

---

## CN-012: Deployment decisions (interprets R27; Plan phase 13)

| Field | Value |
|---|---|
| Date | 2026-10-11 |
| Status | Proposed (built in Phase 13, awaiting owner approval) |
| Changes | Operational; no rule or behaviour of the business changes |
| Source | Phase 13 |

**1. What was built, and what was not.** The files and scripts to put the system on IIS: `Publish-Release.ps1`, `Deploy-Release.ps1`, `Rollback-Release.ps1`, `Backup-Database.ps1`, `web.config` for Web and Api, `appsettings.Staging.json` and `appsettings.Production.json` for the three hosts, and the runbooks `iis-setup.md` and `rollback.md`. **Nothing was installed or deployed on any server** by this phase: there is no server in the build environment. The first real deploy, to Staging, is the owner's step (RC-15), and the rollback rehearsal on it is RC-16.

**2. One release folder, built once.** `Publish-Release.ps1` runs the tests (a red build produces no release), publishes the three hosts and builds the EF migration bundle into `artifacts\<version>`. A version is built once. The same folder goes to Staging and then to Production.

**3. The deploy order is fixed and the backup cannot be skipped (R27).** Verified full backup → sites offline and Jobs stopped → copy of the current files → migration bundle → new files → sites back → `/health/ready` of both sites. The script has no option to skip the backup, and a test checks the order. If the migration fails, nothing is replaced and the sites stay offline for a person to decide (`rollback.md` section 2). If the sites do not become ready, the previous files are put back automatically and the sites stay offline, because the database is then at the new schema and only a person should decide between fixing forward and restoring the backup.

**4. Rollback.** Migrations go forward only. Files can always go back (`Rollback-Release.ps1 -Snapshot`); the database goes back only from the pre-deploy backup, with `-RestoreDatabase`, which asks for confirmation and throws away what was entered after the backup.

**5. Settings and secrets.** Environment variables of the application pool (or of the Jobs service) carry the connection string, certificate thumbprints and host names; no secret is in a file in the site folder (the secret-scan test and a web.config test enforce it). `AllowedHosts` is set per site.

**6. Logs.** Serilog writes a daily file per host (30 kept, 50 MB each) to the folder in `Logging:File:Path`. Before a line is written, passwords, keys, tokens, bearer and JWT strings, authorization headers and connection-string credentials are masked in every property and in exception text (`LogRedaction`, tested). Outside Development the console provider is removed so nothing unmasked goes anywhere else.

**7. Health.** `/health/live` (the process) and `/health/ready` (database reachable and no pending migration, 503 otherwise) on Web and Api; each answers one word. The Jobs service is watched as a Windows service and by its log.

**8. Backups.** Full nightly (30 days kept), differential every 4 hours (7 days), log every 15 minutes (7 days), each verified, as scheduled tasks. This gives the 15-minute recovery point of `backup-restore.md`. A copy off the server is the owner's routine.

**Impact.** New package: Serilog.Extensions.Hosting and Serilog.Sinks.File (Infrastructure). The Api's `/health/live` now answers the word `Healthy` (it answered an empty 200). No database change.

## CN-013: Exemption reason on sales invoice lines (meets TAX-3; closes the main part of B-30)

| Field | Value |
|---|---|
| Date | 2026-11-13 |
| Status | Proposed (built, awaiting owner approval) |
| Changes | One deferred rule is now enforced (TAX-3); no rule text changes; no figure changes |
| Source | CN-011 item 2, backlog B-30 |

**1. What changes for the user.** A sales invoice line whose tax is exempt must name an exemption reason (the reasons managed on the Taxes page). The invoice form has a new "Exemption reason" column. Issuing an invoice with an exempt line that has no reason, or whose reason was switched off, is refused with `TAX-3` before a number is spent, and the draft stays a draft. A reason chosen on a line that is not exempt is ignored and not stored. The API's `SalesInvoiceLineRequest` takes an optional `TaxExemptionReasonId`.

**2. Snapshot (INV-7).** At issue the reason's wording is copied onto the line (`TaxExemptionReasonText`), so changing or switching off a reason later never changes an issued or printed invoice. The invoice page and the print show the reason under the tax of an exempt line, in Arabic and English labels. Both wordings of the reason are copied (`Text` and `TextAr`); the Arabic print and the Arabic invoice page show the Arabic wording and fall back to the English one when the reason has no Arabic text. The English print shows the English wording.

**3. Database.** Migration `InvoiceExemptionReason`: three columns (id, English and Arabic wording) on `sales.InvoiceItem`, a composite foreign key to `core.TaxExemptionReason`, and `CK_InvoiceItem_ExemptReason` (ERD 6.3): an exempt line has a reason id or a reason text. Exempt lines issued before this change have no reason and are never rewritten (INV-4); the migration gives them an empty text so the constraint holds for every row, and the print skips an empty text. No figure and no total changes.

**4. Decision for the owner (answered 2026-11-13).** The owner confirmed that the reason must show on the print in Arabic as well; this is built as described in item 2. Open: should an exempt sale on an old invoice be re-issued with reasons? Nothing is changed on old invoices; an accountant may want a list of them (lines with an empty text).

**5. Not covered (stays in B-30).** Purchase invoice lines and credit-note/return lines carry the tax type snapshot but not a reason. ERD 6.3 asks for the reason on sales lines only, so this change follows the ERD; say so if the tax authority needs it on credit notes too.

**Tests.** Domain: refused without a reason, refused with an unknown reason, wording kept and non-exempt lines keep none; the golden files give their exempt lines a reason and every figure is unchanged. Integration: the full path through the handlers (refused, unknown reason, issued with wording, switched-off reason). Rule TAX-3 in `Rules.csv` is now Covered.

**5. The accountant's list (owner's choice, 2026-11-13).** A report lists the exempt lines issued before a reason was required (Reports > "Exempt lines without a reason", and `GET /api/v1/reports/exempt-without-reason`), with invoice, date, customer, line and net amount, so the accountant can decide what to do with them. It changes no invoice. It needs the same permission as the tax report.

**Impact.** One migration, no data loss. Files: `SalesInvoice.cs`, `SalesInvoiceManagement.cs`, `SalesConfigurations.cs`, the sales invoice pages and print, `LineEditor.cs`, `ApiContracts.cs`, `Endpoints.cs`, two resource files. Production: the migration bundle applies it; nothing else to run.

---
## CN-014: The rest of the API surface (closes B-21; extends CN-009)

| Field | Value |
|---|---|
| Date | 2026-11-13 |
| Status | Proposed (built, awaiting owner approval) |
| Changes | 119 new endpoints on `/api/v1`; no rule, table or existing endpoint changes |
| Source | CN-009 item 8, backlog B-21 |

**1. What was added.** Every operation the apps need to run the business day, one endpoint per handler, under the same rules as CN-009 (JWT, ProblemDetails, paging, rate limits):

| Area | Routes |
|---|---|
| Reference data (read) | `branches`, `warehouses`, `categories`, `units`, `taxes`, `exemption-reasons`, `financial-accounts`, `expense-categories`, `income-categories` |
| Customers and suppliers | `customers/{id}` and `customers/{id}/credit`, create and change customers; `suppliers` list, get, create, change |
| Sales | revise, delete, cancel and notes on `sales-invoices/{id}`; `sales-returns` (list, get, create, revise, delete, post) and `sales-invoices/{id}/returnable-lines`; `credit-notes`; `sales-invoices/{id}/price-adjustments` and `/apply-credit` |
| Payments | refund, void, allocations and cheque clearing on `payments/{id}`; `online-payments` (start, read, refresh, refund) |
| Expenses and income | list, get, create, post, void, delete for both |
| Purchasing | `purchase-orders`, `purchase-invoices`, `purchase-returns` (list, get, create, revise, delete, plus approve, cancel, close and post where the rule has them) and `purchase-invoices/{id}/returnable-lines` |
| Stock | `stock/on-hand`, `stock/ledger`, `stock/valuation`, `stock/reconciliation`, `stock/opening-balance`; `stock-adjustments`, `stock-counts`, `stock-transfers` with every step of their flows |
| Reports | `reports/ageing`, `reports/cash-book`, `dashboard` (next to the existing `reports/tax`) |

**2. Same rules, no new ones.** An endpoint only maps a request to one command or query and the result to a body or a problem. The permission on each endpoint is the one on its handler (a test now reads it from the endpoint's own signature for every endpoint, instead of a hand-kept table), and the permission matrix test sends every endpoint to every system role. `Idempotency-Key` is required on the operations that move money or stock or cannot safely be repeated: cancel, return and purchase postings, transfers, count and adjustment approval, opening balance, refunds, voids, allocations, price adjustments, applying credit, expense and income posting and voiding, starting and refunding an online payment. An enum travels as its name; a number or an unknown name is a 400 that names the field.

**3. Left out on purpose.** Administration and configuration: creating or changing branches, warehouses, taxes, financial accounts, expense and income categories, activity settings, roles, users, subscriptions and the Platform Admin. **Added at the owner's request (2026-11-13):** creating and changing products (with their units, barcodes and prices), categories and units, and switching customers, suppliers, products, categories and units on and off (15 endpoints). The online-payment gateway settings (they hold secrets, never through the API). File operations: attachment upload and download and the Excel export (B-36). The apps can read all reference data but change it only on the web.

**4. Shapes.** An endpoint answers with the Application view of the thing, as in CN-009 item 8; the shapes move to `Bmp.Contracts` when the MAUI project starts (B-20). Requests are in `Bmp.Contracts` and carry no business id.

**5. Known point.** `online-payments` takes the success and cancel addresses from the caller and checks only that they are absolute (OPY-2). A member of a business could send their customer to any site after paying. Low risk (the member is trusted and signed in) but real: an allowlist per business is B-35.

**Tests.** The permission policy of every endpoint equals its handler's; the matrix runs every endpoint for every role; four new API tests walk the reference lists and the stock check, customer create and change, invoice revise, note, delete and cancel, a sales return from draft to posted with its key, and enum errors. The routes were checked for duplicates.

**Impact.** `Bmp.Contracts` (new request records), `Bmp.Api` (six endpoint files and one helper file), two resource texts (`Errors.Validation.ValueInvalid`). No database change, no migration, no change to an existing endpoint.

---
## CN-015: Return hosts for online payments (OPY-2; closes B-35)

| Field | Value |
|---|---|
| Date | 2026-11-13 |
| Status | Proposed (built, awaiting owner approval) |
| Changes | A business must name the sites a paying customer may be sent back to; one migration (`GatewayReturnHosts`) |
| Source | CN-014 item 5, backlog B-35 |

**1. The rule.** Starting an online payment needs a success address and a cancel address. Both must now be **https** on a host the business listed in its gateway settings (new field "Return hosts", host names only, at most ten, any letter case). Anything else is refused with `OPY-2` before the provider is called and nothing is saved. In Test mode only, plain `http://localhost` is accepted when `localhost` is listed, for development.

**2. Why.** The address came from whoever started the payment (the web page or the API) and was only checked to be absolute. A member could send a customer to any site right after paying.

**3. What the owner must do.** **Every business that already pays online must list its hosts once** (the web site's own host, for example `app.example.com`, and any app's). Until then nobody can start an online payment: the screen says the return address is not allowed. The gateway page shows this site's own host as a hint. A new business has no hosts, so online payment stays closed until it names one (safe by default). Saving the page with the field left blank keeps the stored list through the API and the code; the page sends what is in the box, so clearing it clears the list.

**4. Not changed.** The webhook route, signatures, amounts and the payment states are as before. The provider receives the same addresses with the reference added.

**Tests.** Domain: host normalisation (case, separators, duplicates, addresses and ports refused, ten at most), https only, longer or look-alike hosts refused, empty list allows nothing, a missing value keeps the list, `localhost` over http in Test mode only. Integration: initiating with a stranger's host in either address, with http, with a look-alike host and with no hosts is refused and creates nothing; a listed host in any letter case works.

**Impact.** One migration (a column with an empty default), `OnlinePayments.cs`, `OnlinePaymentManagement.cs`, the gateway settings page, two resource texts for the errors and four for the page. First deploy and every existing business: set the return hosts (`first-deploy.md` step 4).

---
## CN-016: Lists are paged in SQL (closes B-19; extends CN-009 item 7)

| Field | Value |
|---|---|
| Date | 2026-11-13 |
| Status | Proposed (built, awaiting owner approval) |
| Changes | 15 list queries cut their page in the database; no rule, table, route or response shape changes |
| Source | CN-009 item 7, backlog B-19 |

**1. The problem.** The API read a whole list, then cut the page out of it in memory. With thousands of invoices every page request read thousands of rows, and the names of every customer or supplier of the business.

**2. What changed.** A list query takes an optional `Page` (a `PageRequest`). When it is given, the handler asks the database for a count and for one page (`OFFSET`/`FETCH`), reads only the names of the parties on that page, and answers with a `PagedList<T>`: still an `IReadOnlyList<T>`, so no handler signature changed, and it carries the page, the size and the total. When it is not given (the web pages) the list comes back whole, as before. The API passes the page and reads the numbers from the answer; its `page`, `pageSize`, `totalCount`, `totalPages` and `hasNext` are what they were.
Lists done: customers, suppliers, products, sales invoices, sales returns, credit notes, payments, expenses, income, purchase orders, purchase invoices, purchase returns, stock adjustments, stock counts, stock transfers.

**3. Left as it was.** The small reference lists (branches, warehouses, categories, units, taxes, exemption reasons, accounts, expense and income categories) are still cut in memory: they are short by nature. The stock on-hand list groups balances by warehouse and product in memory and is not paged in SQL yet, and the web list pages still read whole lists (B-37).

**4. Stable pages.** Every ordering now ends with the row's id, so rows with the same creation time cannot appear on two pages or on none.

**Tests.** `SlicingTests` runs on a real (SQLite) database in the build, with rows that share one creation time: an unpaged list is a plain list; a page knows the whole count; pages cover every row once; a page past the end is empty with the total; a projection reads only the page and the shaped rows keep the paging; a page request is clamped. An API test pages invoices and checks the totals, no overlap, and that a filter applies before the page is cut (needs SQL Server). The existing query-count test over every list still holds: the number of commands does not grow with the rows.

**Impact.** `Querying/Paging.cs` (new types), 15 handlers, the API's `Paged` helper and the list routes. No database change. Test project: `Microsoft.EntityFrameworkCore.Sqlite` (tests only).

---
## CN-017: Human resources module (new module `HR`; Oman defaults)

| Field | Value |
|---|---|
| Date | 2026-12-22 |
| Status | Proposed (built, awaiting owner approval) |
| Changes | New module `HR` (depends on `EXPENSES`), 10 permissions (81 to 91), 14 tables in schema `hr`, screens in the single-machine host |
| Source | Owner request: employees, leave, payroll and attendance, following the Sultanate of Oman, payroll posting an expense, employee self service |

**1. What it adds.** Departments and positions; the employee file (personal, job, bank and insurance data, documents with expiry dates, a link to a sign-in account); leave types, yearly balances with carry-over, public holidays and leave requests with approval; a daily attendance sheet and a monthly summary with late minutes and overtime; salary (basic plus housing, transport and other allowances), loans with monthly instalments, one-off bonuses and deductions; a monthly payroll (draft, approved, paid) with printable payslips; an end-of-service estimate; an HR overview. An employee whose account is linked to the file opens **My HR**: balances, leave requests and own payslips.

**2. Oman defaults** (all editable in HR settings, none is legal advice): weekend Friday and Saturday; 30 days annual leave (15 carried over), sick 70, maternity 98, paternity 7, marriage 3, bereavement 3, Hajj 15; social insurance 7% employee and 11.5% employer on the insurable salary up to 3,000 OMR, for Omanis only; overtime 1.25 times the hourly basic; 30 days to the pay month; gratuity 15 days of basic pay per year for the first three years and 30 days after, plus unused leave.

**3. Money.** Paying a payroll posts **one expense** for the net pay in the category `PAYROLL` ("Salaries and wages") from the chosen cash or bank account, through the normal expense posting (so the cash book and reports see it). The employer's insurance share is kept in the run totals; it is not part of that expense.

**4. Permissions.** `Employees.View/Manage`, `Leaves.View/Manage/Approve`, `Attendance.View/Manage`, `Payroll.View/Manage/Approve` (the three `Payroll.*` are sensitive). Manager: employees, leave and attendance. Accountant: payroll. Owner: all. Self service needs only a sign-in account linked to an employee. No system role was added.

**5. Existing businesses.** At start-up `HrRollout` switches the module on for businesses whose plan includes it (Standard, Professional, Trial), grants the permissions to the system roles once, and adds the default leave types and settings. New businesses get the same from the plan seed and the activity seeder.

**6. Not in this change.** No API routes (screens only), no web-host pages, no payroll file for the bank, no tax on salary (Oman has none), no shift roster.

**Tests.** `HrTests` (pay calculation, social insurance cap, loans, gratuity, leave days, attendance, payroll states); tenant-leak tests for the 14 new tables; a screens flow that hires, approves leave, marks attendance, builds, approves and pays a payroll, opens the payslip and the employee's own page; the sample data now fills HR.

**Impact.** New: `Domain/Hr`, `Application/Hr`, `HumanResources` migration, `Standalone/Pages/Hr`. Changed: module and permission catalogues, plan catalogue, system roles, resources (English and Arabic), `docs/Modules.md`, `docs/Permissions.md`.

## CN-018: HR files for the bank and the insurance fund, attendance import, document alerts

| Field | Value |
|---|---|
| Date | 2026-12-28 |
| Status | Proposed (built, awaiting owner approval) |
| Changes | Three payroll files, an attendance file import, a page and a header alert for expiring documents; no new permission, no schema change |
| Source | Owner request: improvements for the Oman HR section |

**1. Payroll files.** From an approved or paid run (never a draft) the payroll page offers: the **salary transfer list** (CSV: employee number, civil ID, name, bank, account or IBAN, amount, OMR, period), the **social insurance (PASI) statement** (Excel: insurable salary capped at the setting, the employee and employer shares, totals) and the **payroll register** (Excel). They need `Payroll.View`, are audited (`Payroll.Exported`) and use a general layout: a bank that asks for its own layout needs the file reshaped. An employee without bank details shows `MISSING` in the account column.

**2. Attendance import.** `Attendance.Manage` may send a CSV (employee number, date, check in, check out, optional status). The whole file is checked first; one wrong line saves nothing and each problem is listed with its line number. A day that already has attendance is replaced.

**3. Expiring documents.** A page lists the documents that expired or expire within 30, 60, 90 or 180 days; the HR icon in the header carries the number of those within 30 days (for members who may see employees).

**4. Already there.** Overtime is paid in the payroll from the attendance minutes, and unused leave is carried over (up to each type's maximum) when a new year's balance is first opened. Monthly accrual of annual leave is **not** built: it needs a policy decision (when the entitlement starts and whether a request may use days not yet earned).

**5. Technical.** Included collections now load as split queries by default and the cleanup jobs order before they page (these were the two warnings in the log). Every release carries `BMP-Standalone-<version>-win-x64.zip` beside the installer.

**Tests.** The screens flow now exports the three files (a draft is refused), imports a wrong and a good attendance file and opens the expiring page.

**Impact.** New: `Application/Hr/HrExports.cs`, `AttendanceImport.cs`, pages `Hr/Attendance/Import`, `Hr/Employees/Expiring`. Changed: payroll page, layout, resources.

---
## CN-019: Backups and restore inside the program

| Field | Value |
|---|---|
| Date | 2026-12-28 |
| Status | Proposed (built, awaiting owner approval) |
| Changes | A platform-admin page to back up, download, delete and restore the whole platform; a daily backup; browser tests of the shell; no schema change, no new permission |
| Source | Owner request: backup and restore |

**1. What a backup is.** One zip: every table (a line of JSON per row, read inside one snapshot when the database allows it) and every attached file. It is made through the program's own database login, so it works on a shared web host where SQL Server's `BACKUP DATABASE` cannot be used. It holds every company's data, so only the **platform admin** (`PlatformAdminOnly` handlers and the `/Admin` policy) can see the page; the Activity's own members never can.

**2. Restore.** Same program version only (the last migration and the table list are compared). A "before restore" copy is made first. Inside one transaction the append-only triggers and foreign keys are switched off, every row is replaced, then triggers are on again and `WITH CHECK CHECK CONSTRAINT` re-validates the data: a damaged file changes nothing. Files are written back and caches cleared. Created, deleted and restored are audited (the restore entry is written after the restore, into the data that stands).

**3. Daily copy.** A worker in the Standalone host makes one backup a day and keeps the last 14 (`Backup:Daily`, `Backup:KeepDaily`, `Backup:Directory`). Copies are on the same disk as the data, which the page says: a download kept elsewhere is the real protection.

**4. Not covered.** A backup does not move across program versions; `machine-secrets.json` (the signing keys of the API tokens) is not in it; scheduled copies to another place are not built.

**5. Browser tests (CN-018 follow-up).** `tests/Bmp.Ui.Tests` drives Chromium against the real host: the header icons, the side menu of the open group, the group picker, the page finder, the phone menus, no sideways scroll, a cashier's limited menu, a sweep for untranslated Arabic labels, and the backup page. CI installs Chromium and fails when it is missing.

**Tests.** The screens flow makes a backup, downloads it, changes data and a file, refuses a backup of another version, refuses an unconfirmed restore, restores, then checks the data and file are back, foreign keys are trusted, triggers are enabled, the audit log is append-only again and the company can still work.

**Impact.** New: `Application/Admin/BackupManagement.cs`, `Application/Abstractions/BackupAbstractions.cs`, `Infrastructure/Backup`, `Standalone/Jobs/BackupWorker.cs`, page `Admin/Backups`. Changed: `web.config`, sidebar, `site.js` (a form may carry `data-confirm`), resources.

## Approvals recorded without a change note

These were decided while documents were still drafts, before freezing, so no change note is needed. They are listed for traceability.

| Date | Item | Document |
|---|---|---|
| 2026-10-04 | Business Rules §14 defaults confirmed; configurable values moved to settings (§16, CFG-1..6) | Business Rules v1.0 final |
| 2026-10-04 | ERD decisions E-3..E-13 approved | ERD v2.0 |
| 2026-10-04 | Architecture v1.0, Modules v1.0, Permissions v1.0 approved; O-1 (no storekeeper receipt in v1, backlog B-7) and M-4 (no stock back-fill on re-enabling Inventory) accepted | Architecture, Modules, Permissions |
