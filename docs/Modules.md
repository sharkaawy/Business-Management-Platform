# Business Management Platform: Modules, Plans and Limits v1.0

**Status:** Approved 2026-10-04 (Project Plan v2.0, task 0.5)
**Inputs:** Business Rules §3 (PLN-1..11), §16 (CFG-2); ERD v2.0 §3.6–3.7.
**Note:** every plan value below is **seed data**. The Platform Admin edits plans, plan modules and plan limits at runtime (CFG-2). Changing them needs no release.

---

## 1. Module catalogue

| Code | Name | Core | Depends on | Contents | Permission prefixes |
|---|---|---|---|---|---|
| `PLATFORM` | Platform | ✓ | — | Activity profile, subscription view, cancellation request, data export | `Activity`, `Subscription`, `Data` |
| `USERS` | Users and Roles | ✓ | — | Members, invitations, roles, branch scope | `Users`, `Roles` |
| `BRANCHES` | Branches | ✓ | — | Branches, warehouses, locations | `Branches`, `Warehouses` |
| `SETTINGS` | Settings | ✓ | — | Activity settings, numbering series, payment methods | `Settings` |
| `AUDIT` | Audit | ✓ | — | Audit log viewer | `Audit` |
| `PRODUCTS` | Products | | — | Products, units, categories, prices, barcodes | `Products` |
| `CUSTOMERS` | Customers | | — | Customers, credit limits | `Customers` |
| `SUPPLIERS` | Suppliers | | — | Suppliers | `Suppliers` |
| `TAXES` | Taxes | | — | Activity taxes, exemption reasons | `Taxes` |
| `SALES` | Sales | | `CUSTOMERS`, `PRODUCTS`, `TAXES` | Invoices, returns, credit notes, customer credit | `Invoices`, `Returns`, `CreditNotes`, `CustomerCredit` |
| `SALES_ORDERS` | Sales Orders | | `SALES` | Sales orders, reservations | `SalesOrders` |
| `INVENTORY` | Inventory | | `PRODUCTS` | Balances, movements, transfers, adjustments, counts, opening balances | `Inventory` |
| `PURCHASES` | Purchases | | `SUPPLIERS`, `PRODUCTS`, `TAXES` | Purchase orders, purchase invoices, purchase returns, supplier credit | `PurchaseOrders`, `PurchaseInvoices`, `PurchaseReturns` |
| `PAYMENTS` | Payments | | — | Cash/bank accounts, receipts, disbursements, allocations, refunds | `Payments`, `Accounts` |
| `EXPENSES` | Expenses and Income | | `PAYMENTS` | Expenses, income, their categories | `Expenses`, `Income` |
| `ONLINE_PAYMENTS` | Online Payments | | `PAYMENTS`, `SALES` | Gateway setup (Thawani), payment links, online refunds | `OnlinePayments` |
| `POS` | Point of Sale | | `SALES`, `PAYMENTS` | POS screen (web and MAUI) | `Pos` |
| `HR` | Human Resources | | `EXPENSES` | Employees, departments, documents, leave, attendance, payroll, loans, payslips, self service | `Employees`, `Leaves`, `Attendance`, `Payroll` |
| `REPORTS` | Reports | | — | Dashboards, exports; each report also needs its own data module | `Reports`, `Dashboard` |

**Dependency graph (acyclic, verified by a seed test):**

```text
CUSTOMERS ─┐
PRODUCTS ──┼──► SALES ──► SALES_ORDERS
TAXES ─────┤       │
           │       ├──────────────► ONLINE_PAYMENTS ◄── PAYMENTS ──► EXPENSES
SUPPLIERS ─┴──► PURCHASES          POS ◄── SALES + PAYMENTS
PRODUCTS ─────► INVENTORY
```

Arrows read "is required by".

---

## 2. Module behaviour

| ID | Behaviour | Rule |
|---|---|---|
| M-1 | **Enabling** a module whose dependencies are disabled: the admin screen offers to enable the missing dependencies in the same operation. If the admin declines, the operation fails with the list of missing modules. | PLN-4 |
| M-2 | **Disabling** a module that an enabled module depends on fails, and the error lists the dependants. Core modules cannot be disabled. | PLN-4, PLN-5 |
| M-3 | A disabled module hides its menus, returns `403` with code `MODULE_DISABLED` from its API, and makes its permissions ineffective. Data is kept. | PLN-6, ROL-2 |
| M-4 | **`INVENTORY` disabled:** invoices and purchase invoices still work, but **no stock movements are posted** and stock checks are skipped, even for `TrackInventory` products. Existing history is frozen. Re-enabling does **not** back-fill movements; the Activity is warned to run a stock count. | PLN-6 |
| M-5 | **`TAXES` disabled is not possible while `SALES` or `PURCHASES` is enabled** (dependency). An Activity with no tax obligations uses the Exempt or Zero-rated tax. | TAX-2 |
| M-6 | **`REPORTS`** gates the reports area. Each report also requires the module that owns its data (the tax report needs `SALES` or `PURCHASES`; the stock report needs `INVENTORY`). | ROL-2 |
| M-7 | Module changes from a plan change apply per SUB-7: an upgrade immediately, a downgrade at the end of the cycle. Admin overrides (`Source = AdminOverride`) survive plan changes until removed. | PLN-2, PLN-11 |

---

## 3. Plans (seed)

| Plan | Code | Trial | Billing | Price (OMR) |
|---|---|---|---|---|
| Trial | `TRIAL` | ✓ 14 days | — | 0 |
| Basic | `BASIC` | | Monthly / Yearly | Set by Platform Admin |
| Standard | `STANDARD` | | Monthly / Yearly | Set by Platform Admin |
| Professional | `PRO` | | Monthly / Yearly | Set by Platform Admin |

Monthly and yearly prices are separate `Plan` rows (`BASIC_M`, `BASIC_Y`, …) sharing the same modules and limits.

### 3.1 Plan × module

| Module | Trial | Basic | Standard | Pro |
|---|---|---|---|---|
| Core (`PLATFORM`, `USERS`, `BRANCHES`, `SETTINGS`, `AUDIT`) | ✓ | ✓ | ✓ | ✓ |
| `PRODUCTS`, `CUSTOMERS`, `TAXES`, `SALES` | ✓ | ✓ | ✓ | ✓ |
| `PAYMENTS` | ✓ | ✓ | ✓ | ✓ |
| `REPORTS` | ✓ | ✓ | ✓ | ✓ |
| `POS` | ✓ | ✓ | ✓ | ✓ |
| `SUPPLIERS`, `PURCHASES` | ✓ | | ✓ | ✓ |
| `INVENTORY` | ✓ | | ✓ | ✓ |
| `EXPENSES` | ✓ | | ✓ | ✓ |
| `HR` | ✓ | | ✓ | ✓ |
| `SALES_ORDERS` | ✓ | | | ✓ |
| `ONLINE_PAYMENTS` | | | | ✓ |

Trial gets every module except `ONLINE_PAYMENTS` (no live gateway during a trial).

### 3.2 Plan × limit

`-1` = unlimited (PLN-7).

| Limit | Unit | Trial | Basic | Standard | Pro |
|---|---|---|---|---|---|
| `MAX_USERS` | members | 3 | 3 | 10 | -1 |
| `MAX_BRANCHES` | branches | 1 | 1 | 3 | -1 |
| `MAX_WAREHOUSES` | warehouses | 2 | 1 | 6 | -1 |
| `MAX_PRODUCTS` | active products | 100 | 1,000 | 10,000 | -1 |
| `MAX_INVOICES_MONTH` | issued invoices | 100 | 500 | 5,000 | -1 |
| `MAX_STORAGE` | MB | 200 | 1,024 | 10,240 | 51,200 |

**Counting (PLN-8, PLN-9):**

| Limit | Counts |
|---|---|
| `MAX_USERS` | Memberships with `Status = Active` (pending invitations excluded; acceptance is blocked when full) |
| `MAX_BRANCHES`, `MAX_WAREHOUSES`, `MAX_PRODUCTS` | Rows with `Status = Active` |
| `MAX_INVOICES_MONTH` | Invoices with `IssuedAtUtc` in the current calendar month **in the Activity's time zone**; Drafts excluded; Cancelled included (the number was used) |
| `MAX_STORAGE` | Σ `Attachment.SizeBytes` |

Reactivating a record counts as creating it: it is blocked when the Activity is at the limit (PLN-10).

---

## 4. Seeded on Activity creation (ACT-2)

| Item | Seed |
|---|---|
| Branch | `MAIN`, `IsMain = 1` |
| Warehouse | `WH-MAIN` in the main branch |
| Taxes | From the country's tax catalogue (Oman: `VAT-STD` 5%, `VAT-ZERO`, `VAT-EXEMPT`), linked to their templates (CFG-5) |
| Payment methods | Cash, Bank, Card (ACT-2) |
| Financial accounts | `CASH-MAIN` (Cash, main branch) |
| Units | Piece, Box, Carton, Kilogram, Gram, Litre, Metre, Hour, Service |
| Roles | Copies of the six system role templates (`Permissions.md`) |
| Numbering | One `DocumentSequence` per document type for the main branch |
| Settings | `ActivitySettings` with defaults (ERD §3.4) |
| Modules | `ActivityModule` rows from the Trial plan, `Source = Plan` |
| Subscription | Created when the Activity is **approved** (SUB-2), not at registration |
