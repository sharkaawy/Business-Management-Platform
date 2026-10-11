# Business Management Platform: Full Project Plan v2.0

Supersedes `Project Plan v1.0.md`. This version builds each known risk's fix **into** the phase that would otherwise cause it. Every risk has an ID (`R1`…`R30`) that appears in the phase where it is prevented and in the exit gate that proves it.

**Revision:** v2.1 (2026-10-04): D7 amended by CN-001 (`Change Notes.md`).

**Inputs:** ERD v1.0, Business Rules v1.0 (rule IDs, e.g. `INV-4`), solution layout (Domain / Application / Infrastructure / Web / Api + tests).
**Stack:** .NET 10, EF Core 10, SQL Server, ASP.NET Core Identity, Razor Pages then Blazor, MAUI, IIS.

---

## A. Decisions frozen in Phase 0 (change control applies afterwards)

| # | Decision | Fixes |
|---|---|---|
| D1 | **Separate `Api` project.** Web and Api both call the same Application services. No business logic in Razor Pages, controllers or Blazor components. | R19, R20 |
| D2 | **No generic repository.** Use EF Core `DbContext` behind `IUnitOfWork` for writes, and dedicated `*QueryService`s for reads (projection to DTOs). Specific repositories only for aggregates with real invariants. | R18 |
| D3 | **One writer for stock.** `IStockPostingService` is the only code that touches `StockBalance` and `StockMovement`. Entity setters are `internal`, and an architecture test enforces it. | R6, R7 |
| D4 | **Tenant safety is layered:** global filter + composite FK `(ActivityId, Id)` + Application guard + leak tests. | R1, R2, R3 |
| D5 | **Business Rules §14 defaults confirmed** (14 items). After sign-off, changes follow the change-control rule in section D. | R29 |
| D6 | **MAUI v1 is online-only.** | R28 |
| D7 | **Money policy:** `decimal(18,3)`, rounding half-away-from-zero per line, one shared `Money`/rounding helper. No inline `Math.Round`. **Amended by CN-001:** unit cost and average cost are `decimal(18,6)`; all totals stay `decimal(18,3)`. | R10, R11, R8 |
| D8 | **Time policy:** all UTC in the DB. `IClock` abstraction for everything time-based (no `DateTime.UtcNow` in domain code). | R16 |

---

## B. Phases

Estimates are ideal dev-days for one developer with Claude Code. **Tests are inside each phase's estimate**, not deferred. A 20% buffer is added at the end (section C).

### Phase 0: Close the design (5 days)

| Task | Output | Fixes |
|---|---|---|
| 0.1 Confirm Business Rules §14 | Rules frozen as v1.0 final | R29 |
| 0.2 Architecture doc: layers, dependency direction, `ITenantContext`, `ICurrentUser`, `IUnitOfWork`, `IClock`, `Result`/`Error` model, API vs Web, logging, secrets | `Architecture v1.0.md` | R18, R19 |
| 0.3 ERD v2 applying Rules §15, plus **composite FK pattern**, filtered-unique-index standard, `RowVersion`, `PermissionVersion` | `ERD v2.0.md` | R2, R12 |
| 0.4 Permission catalogue + role matrix | `Permissions.md` | R4 |
| 0.5 Module dependency graph, plan/limit seed matrix | `Modules.md` | R17 |
| 0.6 **Rule-to-test traceability file** (`Rules.csv`: rule ID, test name, status) | Created empty, filled every phase | R30 |
| 0.7 **Risk register** with owner and verifying test for each risk | Section E below, kept in the repo | all |

### Phase 1: Foundation and guardrails (11 days)

| Task | Rules | Fixes |
|---|---|---|
| 1.1 Solution, projects, `Directory.Build.props`, analyzers, `.editorconfig`, CI build + test | | |
| 1.2 Domain `Common`: `Entity`, `TenantEntity`, audit fields, `RowVersion`, `Result`, domain exceptions, `Money` | GEN | R10 |
| 1.3 `AppDbContext`: global tenant filter, `SaveChanges` stamping, audit interceptor in same transaction, decimal convention | ISO-1, AUD-2 | R1 |
| 1.4 Composite FK convention for every tenant child (`HasForeignKey(ActivityId, X)` to principal `(ActivityId, Id)`) | GEN-2 | R2 |
| 1.5 `ITenantContext` from claims only; request DTOs have no `ActivityId` property (architecture test) | ISO-2..4 | R3 |
| 1.6 Identity, `ActivityMembership`, invites, roles, `[HasPermission]` policy provider, **`PermissionVersion` cache** | USR, ROL | R4, R5 |
| 1.7 `DocumentSequence` service (row-lock allocate, inside caller's transaction) | NUM | R9 |
| 1.8 `IUnitOfWork`, pagination, specification helper, query-count test helper (fails if a list endpoint exceeds N queries) | | R18, R20 |
| 1.9 **Architecture tests (NetArchTest or similar):** Domain has no EF/ASP.NET refs; Application doesn't reference Infrastructure/Web; **`IgnoreQueryFilters` and `FromSql*` allowed only in an allowlist**; only `StockPostingService` writes stock entities; no `DateTime.UtcNow`/`Now` outside `SystemClock` | | R1, R6, R16 |
| 1.10 Test harness: Integration tests on SQL Server (Testcontainers/LocalDB), **tenant-leak base class** (for each tenant entity: tenant B cannot read, update, delete or reference tenant A's row) | ISO | R1, R2 |
| 1.11 Seed: roles, permissions, modules, dependencies, plans, limits, units, payment methods, taxes | | |

**Exit gate G1:** the leak suite is green for every tenant entity; architecture tests are green; a raw cross-tenant insert fails at the **database** level.

### Phase 2: Platform (11 days)

| Task | Rules | Fixes |
|---|---|---|
| 2.1 Activity state machine and bootstrap in one transaction | ACT | |
| 2.2 Plans, Modules, `ModuleDependency` validation (enable adds missing deps or blocks; disable blocked while dependents are enabled, with a clear error) | PLN-4 | R17 |
| 2.3 `ILimitGuard` | PLN-7..10 | |
| 2.4 Subscriptions and **idempotent job**: every transition is a guarded update (`WHERE Status = @expected`) so a double run is a no-op; uses `IClock` and UTC; downgrade only blocks creation and **never deletes** | SUB, PLN-10 | R14, R15, R16 |
| 2.5 Suspended read-only enforcement filter (single place) | ACT-6 | |
| 2.6 Module-enabled gate (API + nav) | ROL-2 | R4 |
| 2.7 Platform Admin UI; users, roles and branch-scope UI | USR, ROL, BRN-3 | |
| 2.8 Audit viewer and audit-coverage test (every audited operation in Rules §13.1 produces an entry) | AUD | |
| 2.9 **Authorization matrix test:** generated from the permission catalogue; every endpoint × every system role; unexpected 200s or 403s fail the build | ROL-6 | R4 |

**Exit gate G2:** register → approve → trial → invite → expire → suspend works end to end; running the subscription job twice changes nothing the second time.

### Phase 3: Business core (8 days)

Branches, Warehouses (+Locations), Units, Categories, Taxes (versioned), Customers, Suppliers, Products (+ProductUnit/Price), Attachments, Settings.
Filtered unique indexes per GEN-10, including `StockBalance` with nullable `LocationId` (filtered indexes or a computed non-null key), tested by "create, deactivate, reuse code" cases. **Fixes R12.**
Rules: BRN, MST, TAX-1..3/7/8.

### Phase 4: Inventory (13 days)

| Task | Rules | Fixes |
|---|---|---|
| 4.1 `IStockPostingService`: **atomic guarded update** (`UPDATE … SET Quantity = Quantity + @d WHERE … AND (Quantity + @d >= 0 OR @allowNegative)`) plus `RowVersion`, writing movement + balance + before/after in one transaction | STK-1..6 | R6, R7 |
| 4.2 Weighted-average cost via `Money` helper; negative-stock cost rule (use last average, recompute on positive part) | STK-12, STK-14/15 | R8 |
| 4.3 Negative-stock policy and permission | STK-10..13 | R6 |
| 4.4 Reversal-only corrections; no update/delete path on movements (DB trigger or deny permission, plus architecture test) | STK-3 | R8 |
| 4.5 Opening balance, Transfers, Adjustments (separation of duties) | STK-9, TRF, ADJ | |
| 4.6 Counts: snapshot at start, **recompute against live balance at approval**, one open count per warehouse enforced by a filtered unique index | CNT-1..4 | R9b |
| 4.7 Reservations, stock reports, **ledger reconciliation query + scheduled check** (`Σ movements == balance`, any drift raises an alert) | RSV | R7 |
| 4.8 **Concurrency test suite:** N parallel sales of the last unit → exactly one succeeds; randomized interleavings of in/out/transfer; final `Σ movements == balance` | | R6, R7 |

**Exit gate G3:** the concurrency suite is green in CI at least 20 consecutive runs; reconciliation reports zero drift.

### Phase 5: Purchases (8 days)

POs → Purchase Invoices (post → Stock IN through `IStockPostingService` only) → Returns. Supplier-invoice uniqueness. Rules: PUR.

### Phase 6: Sales and tax (14 days)

| Task | Rules | Fixes |
|---|---|---|
| 6.1 Tax engine: one class, pure functions, exclusive/inclusive, per-line rounding, exempt vs zero-rated as separate types | TAX-2,4,5 | R10, R11 |
| 6.2 `PricesIncludeTax` locked after first issued invoice (enforced in domain + DB check) | TAX-4 | R11 |
| 6.3 Invoice aggregate: Draft, **Issue = validate → allocate number as the last step → snapshot → stock OUT → audit, all one transaction**; Cancel; derived Overdue | INV-1..12 | R9, R10 |
| 6.4 Returns use the **original invoice snapshot** for price and tax; quantity cap enforced under row lock | RET-1..3 | R10 |
| 6.5 Credit notes and customer credit | RET-4..6 | |
| 6.6 Invoice print/PDF (ar/en, RTL, digits, date formats) | | R21 |
| 6.7 **Golden-file tests:** fixed invoices (inclusive, exclusive, exempt, zero-rated, discounts, returns, credit notes) with expected totals reviewed by an **accountant** before Beta | TAX | R13 |
| 6.8 **Numbering load test:** 50 concurrent issues in one branch produce gapless numbers with no deadlocks; the retry policy is documented | NUM-2 | R9 |

**Exit gate G4:** golden files signed off; load test passes; issue → return → credit note keeps stock, tax and balances consistent in the randomized scenario test.

### Phase 7: Payments and finance (10 days)

**Status: built 2026-10-09 (7.1 to 7.6); decisions recorded in CN-006.**

| Task | Rules | Fixes |
|---|---|---|
| 7.1 Payment, allocation, partial and over-payment, supplier payments | PAY | |
| 7.2 **DB check constraints + domain guards:** `Σ allocations ≤ amount`, `allocation ≤ invoice balance`, `refund ≤ paid − refunded` (validated under row lock) | PAY-6,8 | R22 |
| 7.3 Bank and Cash accounts, Expenses, Income | | |
| 7.4 Payment immutability, void/refund only | PAY-7 | |
| 7.5 Invoice status maintenance on posting | INV-10 | |
| 7.6 Ageing and cash-book reports | | |

### Phase 8: Online payments, Thawani (8 days)

**Status: built 2026-10-09 (8.1 to 8.6); decisions recorded in CN-007. Gate G5 is green locally and CN-007 is approved; RC-6 (check the Thawani adapter against the live API) remains before go-live.**

| Task | Rules | Fixes |
|---|---|---|
| 8.1 Provider abstraction; secrets **encrypted** (Data Protection or KMS), never serialized in DTOs, logs or audit old/new values (masking test) | OPY-1 | R25 |
| 8.2 Webhook endpoint: **verify signature → check amount/currency/reference → idempotency by unique `(Gateway, ProviderEventId)` insert → process in one transaction** | OPY-3..5 | R22, R23, R24 |
| 8.3 Redirect return is informational only; state changes come from the webhook or a server-side status query | OPY-2 | R23 |
| 8.4 Suspended/cancelled tenant: store, don't apply | OPY-7 | R26 |
| 8.5 Pending-expiry job (idempotent), online refund | OPY-6,8 | R14 |
| 8.6 **Test matrix:** valid, duplicate, replayed, forged signature, amount mismatch, unknown reference, out-of-order, suspended tenant, provider timeout | | R22..R26 |

**Exit gate G5:** the whole matrix is green, and a log-grep test finds no secret in captured logs.

### Phase 9: Reports (5 days)

**Status: built 2026-10-09 (tax report, dashboard figures, Excel export, query-count tests); decisions recorded in CN-008. Sales, purchase and inventory report pages are left (B-18).**

Tax reports (output/input by period, rate and branch; exempt and zero-rated; credit-note adjustments), dashboards, Excel/PDF export. Reports read through `*QueryService` with projections, and the query-count helper is applied. **Fixes R20.**

### Phase 10: API hardening (6 days)

**Status: built 2026-10-09 (JWT with rotating refresh tokens, ProblemDetails, rate limits, paging convention, OpenAPI, idempotency keys, endpoint permission matrix, 22 API tests); decisions recorded in CN-009. Endpoints cover the selling loop; the rest follow the apps (B-21).**

Versioned endpoints, JWT, ProblemDetails, rate limiting, pagination conventions, OpenAPI, **idempotency keys** on invoice issue and payment creation, permission policy on every endpoint (the authorization matrix test covers it), API integration tests.

### Phase 11: UI (runs with phases 3–9, plus 12 dedicated days)

**Status: built 2026-10-09 (Arabic and English for every page, server-side direction, language button, localized messages with completeness tests, per-screen checklist); decisions recorded in CN-010. Blazor for POS, invoice editor and stock count is left (B-26); print templates still need the visual check (RC-13).**

Razor Pages per slice as it lands. Blazor for POS, invoice editor, stock count, dashboards, sharing DTOs and validators with the Application layer. ar/en localization, RTL, print layouts, accessibility. **Fixes R19, R21.**
A per-screen checklist: server-side validation shown, permission-driven buttons *and* server enforcement, empty/error states.

### Phase 12: Hardening (8 days)

**Status: built 2026-10-11 (rule traceability gate, security review with fixes, tenant penetration tests through the API, query-count test over every list, load test, backup and restore runbook); decisions recorded in CN-011. The restore drill itself is run by a person (RC-3); two rules are deferred (B-29, B-30).**

Full traceability review (**every rule ID has a test**; unmapped rules block release), load tests (issue, stock posting, reports), backup/restore drill, security review (OWASP top 10 pass, secrets scan, dependency audit), N+1 audit with query-count tests, authZ matrix re-run, penetration-style tenant-isolation attempts through the public API.

### Phase 13: IIS deployment (5 days)

**Status: built 2026-10-11 (publish, deploy, rollback and backup scripts, web.config, per-environment settings, Serilog with redaction, health checks, IIS runbook); decisions recorded in CN-012. Nothing has been installed on a server: the Staging build-out and the rollback rehearsal are RC-15 and RC-16.**

Hosting Bundle, HTTPS, per-environment config, secrets store, **EF migration bundle with a mandatory pre-deploy backup and a verified restore path** (**R27**), health checks, Serilog with redaction, background jobs hosted and monitored, scheduled DB backups, staging → production, rollback runbook rehearsed once on staging.

### Phase 14: MAUI (15 days)

Online-only v1: sign-in, Activity switch, quick invoice/POS, customer lookup, stock check, payment receipt. Consumes the REST API only.

---

## C. Timeline (single developer, ±25%)

| Phase | Days | Cum. |
|---|---|---|
| 0 | 5 | 5 |
| 1 | 11 | 16 |
| 2 | 11 | 27 |
| 3 | 8 | 35 |
| 4 | 13 | 48 |
| 5 | 8 | 56 |
| 6 | 14 | 70 |
| 7 | 10 | 80 |
| 8 | 8 | 88 |
| 9 | 5 | 93 |
| 10 | 6 | 99 |
| 11 | 12 | 111 |
| 12 | 8 | 119 |
| 13 | 5 | 124 |
| **Buffer 20%** | 25 | 149 |
| 14 MAUI | 15 | 164 |

About 30 working weeks (~7 months) to v1.0 on IIS plus MAUI. The estimate is longer than v1.0's 135 days because tests, guardrails and a buffer are now counted instead of assumed.

**Releases:** Alpha after Phase 5 · Beta/MVP after Phase 9 · v1.0 after Phase 13 · v1.1 MAUI.

---

## D. Process rules

1. **Definition of done per slice:** entity + config + migration; service + validators; permission + module gate; audit entries; limits; unit + integration tests citing rule IDs (`Rules.csv` updated); Razor page; API endpoint; docs.
2. **Gates G1–G5 block the next phase.** A red gate is fixed before new features.
3. **Change control (R29):** after Phase 0, a change to a frozen decision or Business Rule requires: a written change note, an impact list (entities, tests, phases), and a version bump of the document.
4. **Scope fence (R28):** deferred and out of v1: POS hardware, multi-currency, FIFO, in-transit transfers, MAUI offline sync, accounting ledger and period closing. Anything new goes to a backlog file, not into the current phase.
5. **Per-phase risk review:** at each gate, re-read the risk register rows for that phase and tick their verifying tests.

---

## E. Risk register (each has a fix and a verifying test)

| ID | Risk | Fix in plan | Verified by |
|---|---|---|---|
| R1 | Tenant leak (missing filter, `IgnoreQueryFilters`, raw SQL) | 1.3, 1.9, 1.10 | Leak suite, architecture test (G1) |
| R2 | Cross-tenant FK | Composite FKs (1.4), Application guard | Raw cross-tenant insert fails (G1) |
| R3 | Client-supplied `ActivityId` | 1.5 | Architecture test on DTOs |
| R4 | Permissions only in UI | `[HasPermission]`, 2.9 | AuthZ matrix test |
| R5 | Stale permission cache | `PermissionVersion` (1.6) | Role change takes effect on next request test |
| R6 | Oversell / negative stock race | Guarded atomic update + RowVersion (4.1) | Concurrency suite (G3) |
| R7 | Balance ≠ ledger | Single writer (D3), 4.7 reconciliation | Reconciliation + property test |
| R8 | Edited or lost history; cost drift | 4.4 reversal-only, 4.2 | No-update-path test; cost golden cases |
| R9 | Numbering gaps/contention | 1.7, 6.3 allocate-last, 6.8 | Load test (G4) |
| R9b | Count overlap / drift | 4.6 | Filtered unique index test |
| R10 | Tax from current price, rounding drift | `Money` helper, snapshots, 6.4 | Golden files |
| R11 | Exempt/zero mixed; `PricesIncludeTax` changed late | 6.1, 6.2 | Golden files; lock test |
| R12 | Soft-delete vs unique index, nullable key | GEN-10, Phase 3 | Reuse-code tests |
| R13 | Oman VAT correctness | Accountant sign-off in 6.7 | Written sign-off before Beta |
| R14 | Non-idempotent jobs | Guarded transitions (2.4, 8.5) | Run-twice tests |
| R15 | Downgrade deleting data | PLN-10 (block only) | Downgrade test |
| R16 | Time zones / UTC | D8, `IClock`, 1.9 | Architecture test + boundary-date tests |
| R17 | Module disable breaks dependents | 2.2 | Dependency tests |
| R18 | Over-engineered repositories | D2 | Review at G1 |
| R19 | Logic in UI, Web ≠ Api | D1 | Architecture test; shared service tests |
| R20 | N+1, heavy aggregates in lists | Query services, query-count helper | Query-count tests |
| R21 | Arabic/RTL print issues | 6.6, Phase 11 | Visual check on print templates |
| R22 | Over-allocation / over-refund | 7.2, 8.2 | Constraint + concurrency tests |
| R23 | Trusting browser redirect | 8.3 | Webhook-only state-change test |
| R24 | Duplicate/forged webhook | 8.2 | Webhook matrix (G5) |
| R25 | Secret leakage | 8.1 | Log-grep and masking tests |
| R26 | Webhook for suspended tenant | 8.4 | Matrix case |
| R27 | Unsafe production migration | Phase 13 backup + restore drill | Staging rehearsal |
| R28 | Scope creep | Scope fence (D.4) | Backlog file review per gate |
| R29 | Decision churn | Change control (D.3) | Change notes exist for each change |
| R30 | Rules without tests | `Rules.csv` traceability | Phase 12 blocks release on unmapped rules |

---

## F. Next steps

1. Confirm Business Rules §14 and the eight decisions D1–D8.
2. Phase 0.2 and 0.3: write `Architecture v1.0.md` and `ERD v2.0.md`.
3. Scaffold the solution (Phase 1.1) with the guardrail tests (1.9) **before** the first entity.
