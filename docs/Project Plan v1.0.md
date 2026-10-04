# Business Management Platform — Full Project Plan v1.0

**Inputs:** ERD v1.0, Business Rules v1.0 (rule IDs cited as `INV-4`, `STK-10`, …), solution layout (Domain / Application / Infrastructure / Web + 3 test projects).
**Stack:** .NET 10, EF Core 10, SQL Server, ASP.NET Core Identity, Razor Pages then Blazor, MAUI, IIS.
**Approach:** Foundation first, then **vertical slices** (entity → config → repo → service → API → UI → tests per module), not layer by layer. This surfaces tenant, transaction and permission problems in the first slice instead of at the end. The roadmap order (entities → fluent → repos → services → API → UI) is kept *inside* each slice.

Effort is in ideal dev-days for one developer working with Claude Code. Treat it as ±30%.

---

## Phase 0: Close the design (3–4 days)

| # | Task | Output |
|---|---|---|
| 0.1 | Confirm the 14 decisions in Business Rules §14 | Rules marked v1.0 final |
| 0.2 | Architecture document: layering rules, dependency direction, `ITenantContext`, `ICurrentUser`, `IUnitOfWork`, result/error model, API vs Web hosting (**decide: separate `Api` project**, recommended for MAUI), logging, config, secrets | `Architecture v1.0.md` |
| 0.3 | ERD v2: apply the 12 impacts in Business Rules §15 | `ERD v2.0.md` |
| 0.4 | Permission catalogue (every `Module.Action` code, mapped to the 6 system roles) | `Permissions.md` |
| 0.5 | Module dependency graph and the Plan/limit seed matrix | `Modules.md` |

**Exit:** no open questions blocking Phase 1; ERD v2 and Rules agree.

---

## Phase 1: Foundation (8–10 days)

| # | Task | Rules |
|---|---|---|
| 1.1 | Solution, projects, references, `Directory.Build.props`, analyzers, `.editorconfig`, CI build | |
| 1.2 | Domain `Common`: `Entity`, `TenantEntity` (ActivityId), audit fields, `IAggregateRoot`, soft-status, `RowVersion`, `Result`/`Error`, domain exceptions | GEN-1..9 |
| 1.3 | `AppDbContext`: global tenant filter, `SaveChanges` stamping (CreatedBy/At, UTC), audit interceptor in same transaction, convention for decimals (money precision) | ISO-1, AUD-2, GEN-3/4 |
| 1.4 | Tenant context: claim-based `ITenantContext`, active-Activity switch, cross-tenant FK guard in Application | ISO-2..4, GEN-2 |
| 1.5 | Identity: users, login, `ActivityMembership`, invites, roles, permission claims + policy provider (`[HasPermission("Invoices.Issue")]`), 5-min permission cache | USR, ROL |
| 1.6 | `DocumentSequence` service (atomic, gapless variant) | NUM |
| 1.7 | `IUnitOfWork`, generic repository only where it adds value (prefer specific repos / query services), pagination, specification helper | |
| 1.8 | Test harness: Domain unit tests, Application tests with fakes, Integration tests on SQL Server (Testcontainers or LocalDB) with a **tenant-leak test base class** | ISO |
| 1.9 | Seed: system roles/permissions, modules, dependencies, plans, limits, units, payment methods, tax defaults | PLN-2, TAX-1 |

**Exit:** a user can sign in, select an Activity, and a test proves tenant B cannot read or write tenant A data via any repository.

---

## Phase 2: Platform module (8–10 days)

| # | Task | Rules |
|---|---|---|
| 2.1 | Activity registration → PendingApproval → approve/reject/suspend/cancel state machine; Activity bootstrap (main branch, warehouse, taxes, roles, trial) in one transaction | ACT-1..11 |
| 2.2 | Plans, Modules, `ModuleDependency` validation, `ActivityModule` effective-set service, admin overrides | PLN-1..6 |
| 2.3 | Limits service (`ILimitGuard`) used by all create-commands | PLN-7..10 |
| 2.4 | Subscriptions: trial, renew, grace, expiry; **background job (idempotent)**; read-only enforcement filter for Suspended | SUB, ACT-6 |
| 2.5 | Module-enabled gate (endpoint filter + UI nav) | ROL-2 |
| 2.6 | Platform Admin UI (separate area): approvals, plans, modules, overrides, subscriptions | |
| 2.7 | Users/roles UI: invite, assign roles/branches, custom roles | USR, ROL, BRN-3 |
| 2.8 | Audit viewer + audit coverage tests | AUD |

**Exit:** a new business can register, be approved, receive a trial, invite staff, and be suspended automatically on expiry.

---

## Phase 3: Business core (6–8 days)

Branches, Warehouses (+ Locations), Units, Categories, Taxes (versioned), Customers, Suppliers, Products (+ ProductUnit, ProductPrice), Attachments, Activity settings.
Rules: BRN, MST, TAX-1..3/7/8.
**Exit:** full CRUD with validation, limits, branch scoping, permissions and audit.

---

## Phase 4: Inventory (10–12 days). Build before Sales, Purchases and POS

| # | Task | Rules |
|---|---|---|
| 4.1 | `StockMovement` + `StockBalance` posting engine (single service, the **only** writer): locking, row version, BalanceBefore/After, reversal support | STK-1..6 |
| 4.2 | Weighted-average costing | STK-14/15 |
| 4.3 | Negative-stock policy (activity + warehouse override + permission) | STK-10..13 |
| 4.4 | Opening balance | STK-9 |
| 4.5 | Transfers (draft/approve/post) | TRF |
| 4.6 | Adjustments with approval and separation of duties | ADJ, ROL-5 |
| 4.7 | Stock counts (snapshot, recompute, one open per warehouse) | CNT |
| 4.8 | Reservations | RSV |
| 4.9 | Stock reports: on-hand, ledger, valuation, low stock, negative | |
| 4.10 | **Concurrency tests:** parallel sales cannot oversell; ledger total always equals balance | |

**Exit:** a property-style test shows `Σ movements == balance` after thousands of random concurrent operations.

---

## Phase 5: Purchases (6–8 days)

Purchase Orders → Purchase Invoices (post → Stock IN, avg cost) → Purchase Returns (Stock OUT). Supplier invoice uniqueness. Rules: PUR, PAY (supplier side deferred to Phase 7).

---

## Phase 6: Sales (10–12 days)

| # | Task | Rules |
|---|---|---|
| 6.1 | Sales Orders and reservations | RSV |
| 6.2 | Invoice aggregate: Draft edit, **Issue** (validate → number → snapshot tax/price → Stock OUT, one transaction), Cancel, derived Overdue | INV-1..12, NUM-2 |
| 6.3 | Tax calculation engine (exclusive/inclusive, rounding, exempt/zero-rated, snapshot) | TAX-4..6 |
| 6.4 | Discount and credit-limit permission checks | INV-8, MST-2 |
| 6.5 | Sales Returns and Credit Notes, customer credit | RET |
| 6.6 | Invoice PDF/print (Arabic + English, RTL) | |
| 6.7 | Sales reports | |

**Exit:** issue → return → credit note round-trips keep stock, tax and balances exactly consistent (golden-file tests).

---

## Phase 7: Payments and Finance (8–10 days)

1. Payment, PaymentMethod, PaymentAllocation, partial/over-payment, supplier payments. Rules PAY-1..9.
2. Bank and Cash accounts, balances.
3. Expenses and Income (+ categories).
4. Refunds and voids.
5. Invoice status maintenance on payment posting (Paid/PartiallyPaid).
6. Finance reports: receivables/payables ageing, cash book.

---

## Phase 8: Online payments, Thawani (5–7 days)

`Infrastructure/Payments` provider abstraction, gateway config with encrypted secrets, transaction lifecycle, **verified idempotent webhook endpoint**, pending-expiry job, online refund. Rules OPY-1..8.
Test against the provider sandbox. Include replay, duplicate, amount-mismatch and suspended-tenant cases.

---

## Phase 9: Tax reports and reporting hub (4–5 days)

Output/input tax by period/rate/branch, exempt and zero-rated totals, credit-note adjustments (TAX-10), plus dashboards (sales, stock, cash, receivables). Export to Excel/PDF.

---

## Phase 10: REST API hardening (5–6 days)

Separate `Api` project (if chosen in 0.2): versioned endpoints, JWT for mobile, ProblemDetails, rate limiting, pagination/filter conventions, OpenAPI, idempotency keys on POST for payments and invoice issue, permission policies on every endpoint, API integration tests.
(Web calls the Application layer directly, and the Api exposes the same use-cases, so there is one implementation of each rule.)

---

## Phase 11: UI (parallel to phases 3–9, 12–15 days of dedicated polish)

- **Razor Pages first** (per roadmap) for each slice as it lands: layout, nav driven by module and permission, RTL/Arabic, validation, tables with server paging.
- **Blazor** for rich screens: POS, invoice editor, stock count, dashboards. Share DTOs and validators.
- Cross-cutting: localization (ar/en), print layouts, accessibility pass.

---

## Phase 12: Testing and quality gate (continuous, plus 6–8 days hardening)

| Layer | What |
|---|---|
| Domain.Tests | State machines (Activity, Subscription, Invoice, Payment, Transfer, Adjustment), costing math, tax math |
| Application.Tests | Every rule ID has at least one test (traceability table in the repo) |
| Integration.Tests | Tenant isolation, concurrency, transactions/rollback, webhook idempotency, audit coverage, limits |
| Non-functional | Load test on invoice issue and stock posting, backup/restore drill, security review (authZ matrix test: every endpoint × every role) |

---

## Phase 13: IIS deployment (4–5 days)

Windows Server + IIS + ASP.NET Core Hosting Bundle, SQL Server instance, HTTPS certificate, `appsettings` per environment, secrets (DPAPI/KeyVault), EF migration bundle with a **pre-deploy backup**, health checks, structured logging (Serilog), background-job hosting, scheduled DB backups, staging then production, rollback runbook.

---

## Phase 14: MAUI mobile (12–15 days)

Scope for v1: sign in, Activity switch, POS/quick invoice, customer lookup, stock check, payment receipt, offline-safe drafts. Consumes the REST API only. Needs the API (Phase 10) stable first.
Decision before starting: offline sync scope (online-only v1 is recommended).

---

## Timeline (single developer, sequential, ±30%)

| Phase | Days | Cumulative |
|---|---|---|
| 0 Design | 4 | 4 |
| 1 Foundation | 10 | 14 |
| 2 Platform | 10 | 24 |
| 3 Business core | 8 | 32 |
| 4 Inventory | 12 | 44 |
| 5 Purchases | 8 | 52 |
| 6 Sales | 12 | 64 |
| 7 Payments/Finance | 10 | 74 |
| 8 Online payments | 7 | 81 |
| 9 Reporting | 5 | 86 |
| 10 API hardening | 6 | 92 |
| 11 UI polish/Blazor | 15 | 107 |
| 12 Hardening | 8 | 115 |
| 13 IIS | 5 | 120 |
| 14 MAUI | 15 | 135 |

About 27 working weeks (~6 months). Phases 5 and 7 can overlap with 6 only if a second developer is available. UI work in Phase 11 is mostly absorbed into earlier phases, so the stated total is conservative.

## Releases

| Release | Contents | After phase |
|---|---|---|
| **Alpha** | Register, approve, users, products, inventory, purchases | 5 |
| **Beta (MVP)** | + Sales, payments, tax, basic reports on Razor | 9 |
| **v1.0** | + API, hardened, deployed on IIS | 13 |
| **v1.1** | MAUI app | 14 |

## Top risks

| Risk | Mitigation |
|---|---|
| Tenant data leak | Global filters + leak-test base class from Phase 1; ISO-3 behavior tested per endpoint |
| Stock/ledger drift under concurrency | Single posting service, row versions, Phase 4.10 property test |
| Gapless numbering vs throughput | Sequence allocated inside the issue transaction; load-test in Phase 12 |
| Tax/VAT legal correctness (Oman) | Have an accountant review TAX rules and the sample invoice before Beta |
| Scope creep (POS, multi-currency, FIFO, in-transit transfers) | All explicitly deferred; the model is future-proofed (CostMethod, CurrencyId) |
| Webhook security | Verification, idempotency, amount match, replay tests in Phase 8 |
| Over-engineering the repository layer | Repositories only where they earn their keep; query services for reads |

## Definition of done (per slice)

Entity + configuration + migration; Application service with validators; permissions and module gate; audit entries; limits where relevant; unit + integration tests citing rule IDs; Razor page; API endpoint; docs updated.

## Immediate next steps

1. Confirm Business Rules §14 defaults.
2. Decide: separate `Api` project (recommended), and MAUI offline scope.
3. Start Phase 0.2 and 0.3 (Architecture and ERD v2), then scaffold the solution (Phase 1.1).
