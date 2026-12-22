# Business Management Platform: Permissions and Roles v1.0

**Status:** Approved 2026-10-04 (Project Plan v2.0, task 0.4). O-1 accepted (backlog B-7); O-2 resolved by CN-002.
**Inputs:** Business Rules §2 (USR, ROL), §5 (BRN-3/4), Modules v1.0.
**Conventions:** codes follow `<Resource>.<Action>` (ROL-3). Each permission belongs to one module (ROL-2). **S** = sensitive: never implied by another permission, granted explicitly (ROL-4). The Application layer declares one permission per handler (Architecture §5.2); this catalogue is the seed for `platform.Permission`.

---

## 1. Principles

| ID | Rule |
|---|---|
| P-1 | Effective permissions = union over the member's active roles (ROL-1), restricted to enabled modules (ROL-2). No deny rules. |
| P-2 | **Owner-only operations are not permissions.** Managing owners, ownership transfer, subscription changes and cancellation requests require `ActivityMembership.IsOwner = 1`. This makes "Manager cannot manage owners or subscription" structural, not configurable. |
| P-3 | **Platform Admin operations** (approve, suspend, plans, modules, limits, platform settings, tax catalogue) require the Identity role `PlatformAdmin` and are not part of any Activity role. |
| P-4 | **Field-level visibility:** without `Products.ViewCost`, cost fields (`UnitCost`, `AverageCost`, margins) are omitted from DTOs, not just hidden in the UI. Without `Inventory.ViewValuation`, stock values (quantity × cost) are omitted. |
| P-5 | **View vs act:** each resource has a `View` permission; acting permissions do **not** imply `View` in the catalogue, but the role editor adds `View` automatically when an acting permission is ticked. |
| P-6 | **Branch scope** (BRN-3/4) limits *which* documents a permission applies to; it never grants a permission. |
| P-7 | Separation of duties (ROL-5): approving needs `Inventory.Approve` **and** a different user from the creator, unless `AllowSelfApproval` is on. |

---

## 2. Catalogue

### Core modules

| Code | Module | S | Description |
|---|---|---|---|
| `Activity.View` | PLATFORM | | View Activity profile |
| `Activity.Edit` | PLATFORM | | Edit profile (name, address, logo) |
| `Subscription.View` | PLATFORM | | View plan, usage and limits |
| `Data.Export` | PLATFORM | S | Full data export (allowed while suspended, ACT-6) |
| `Users.View` | USERS | | List members and invitations |
| `Users.Manage` | USERS | S | Invite, deactivate, assign roles and branches (non-owners only, P-2) |
| `Roles.View` | USERS | | View roles |
| `Roles.Manage` | USERS | S | Create/edit custom roles, edit system role copies |
| `Branches.View` | BRANCHES | | View branches |
| `Branches.Manage` | BRANCHES | | Create/edit/deactivate branches |
| `Warehouses.View` | BRANCHES | | View warehouses and locations |
| `Warehouses.Manage` | BRANCHES | | Create/edit/deactivate warehouses and locations |
| `Settings.View` | SETTINGS | | View Activity settings |
| `Settings.Manage` | SETTINGS | S | Change settings, numbering series, payment methods |
| `Audit.View` | AUDIT | S | View audit log (AUD-3) |

### Master data

| Code | Module | S | Description |
|---|---|---|---|
| `Products.View` | PRODUCTS | | View products, units, categories, prices |
| `Products.Manage` | PRODUCTS | | Create/edit/deactivate products, units, categories |
| `Products.ManagePrices` | PRODUCTS | | Change sale prices |
| `Products.ViewCost` | PRODUCTS | S | See costs and margins (P-4) |
| `Customers.View` | CUSTOMERS | | View customers |
| `Customers.Manage` | CUSTOMERS | | Create/edit/deactivate customers |
| `Customers.ManageCreditLimit` | CUSTOMERS | S | Set credit limits and payment terms |
| `Suppliers.View` | SUPPLIERS | | View suppliers |
| `Suppliers.Manage` | SUPPLIERS | | Create/edit/deactivate suppliers |
| `Taxes.View` | TAXES | | View taxes |
| `Taxes.Manage` | TAXES | S | Create/edit/deactivate Activity taxes and exemption reasons |

### Sales

| Code | Module | S | Description |
|---|---|---|---|
| `Invoices.View` | SALES | | View invoices |
| `Invoices.Create` | SALES | | Create, edit and delete Drafts |
| `Invoices.Issue` | SALES | | Issue (INV-2) |
| `Invoices.Cancel` | SALES | S | Cancel an unpaid issued invoice (INV-6) |
| `Invoices.EditPrice` | SALES | | Change the unit price on a line |
| `Invoices.Discount` | SALES | S | Discount above the role limit (INV-8) |
| `Invoices.OverrideCreditLimit` | SALES | S | Issue above the customer's credit limit (MST-2) |
| `Returns.Create` | SALES | | Create sales return Drafts |
| `Returns.Post` | SALES | | Post returns (creates the credit note, RET-4) |
| `CreditNotes.View` | SALES | | View credit notes |
| `CreditNotes.Issue` | SALES | S | Issue a price-adjustment credit note without goods (RET-4) |
| `CustomerCredit.Apply` | SALES | | Apply customer credit to an invoice (RET-5) |
| `SalesOrders.View` | SALES_ORDERS | | View orders |
| `SalesOrders.Manage` | SALES_ORDERS | | Create/edit/cancel orders |
| `SalesOrders.Confirm` | SALES_ORDERS | | Confirm (reserves stock, RSV-1) |
| `Pos.Use` | POS | | Use the POS screen |

### Inventory

| Code | Module | S | Description |
|---|---|---|---|
| `Inventory.View` | INVENTORY | | Balances, movements, availability |
| `Inventory.ViewValuation` | INVENTORY | S | Stock values (P-4) |
| `Inventory.Transfer` | INVENTORY | | Create and post transfers |
| `Inventory.Adjust` | INVENTORY | | Create and submit adjustments |
| `Inventory.Count` | INVENTORY | | Start and record stock counts |
| `Inventory.Approve` | INVENTORY | S | Approve transfers, adjustments, counts (ADJ-2, P-7) |
| `Inventory.OpeningBalance` | INVENTORY | S | Post opening balances (STK-9) |
| `Inventory.AllowNegative` | INVENTORY | S | Post below zero where the setting allows (STK-11) |

### Purchasing

| Code | Module | S | Description |
|---|---|---|---|
| `PurchaseOrders.View` | PURCHASES | | View POs |
| `PurchaseOrders.Manage` | PURCHASES | | Create/edit/cancel POs |
| `PurchaseOrders.Approve` | PURCHASES | | Approve POs |
| `PurchaseInvoices.View` | PURCHASES | | View purchase invoices |
| `PurchaseInvoices.Manage` | PURCHASES | | Create/edit Drafts |
| `PurchaseInvoices.Post` | PURCHASES | | Post (stock in, PUR-3) |
| `PurchaseReturns.Manage` | PURCHASES | | Create return Drafts |
| `PurchaseReturns.Post` | PURCHASES | | Post returns |

### Finance

| Code | Module | S | Description |
|---|---|---|---|
| `Payments.View` | PAYMENTS | | View payments |
| `Payments.Receive` | PAYMENTS | | Record customer receipts |
| `Payments.Disburse` | PAYMENTS | | Record supplier payments |
| `Payments.Allocate` | PAYMENTS | | Allocate and reallocate payments |
| `Payments.Refund` | PAYMENTS | S | Refund (PAY-8) |
| `Payments.Void` | PAYMENTS | S | Void a wrong payment (PAY-7) |
| `Accounts.View` | PAYMENTS | | View cash/bank accounts and cash book |
| `Accounts.Manage` | PAYMENTS | S | Create/edit accounts |
| `Expenses.View` | EXPENSES | | View expenses |
| `Expenses.Manage` | EXPENSES | | Create, post, void expenses |
| `Income.View` | EXPENSES | | View income |
| `Income.Manage` | EXPENSES | | Create, post, void income |
| `OnlinePayments.View` | ONLINE_PAYMENTS | | View online transactions |
| `OnlinePayments.Initiate` | ONLINE_PAYMENTS | | Create a payment link for an invoice |
| `OnlinePayments.ManageGateway` | ONLINE_PAYMENTS | S | Configure gateway credentials (OPY-1) |
| `OnlinePayments.Refund` | ONLINE_PAYMENTS | S | Refund through the provider (OPY-8) |

### Human resources

| Code | Module | S | Description |
|---|---|---|---|
| `Employees.View` | HR | | View employees, departments, positions, documents, HR settings |
| `Employees.Manage` | HR | | Create/edit employees, documents, departments, positions; terminate; link a sign-in account |
| `Leaves.View` | HR | | View leave requests, balances, leave types, holidays |
| `Leaves.Manage` | HR | | Leave types, holidays, balances; enter or cancel a request for an employee |
| `Leaves.Approve` | HR | | Approve or reject leave requests |
| `Attendance.View` | HR | | View daily and monthly attendance |
| `Attendance.Manage` | HR | | Record attendance |
| `Payroll.View` | HR | S | View salaries, loans, payroll runs, payslips, end of service |
| `Payroll.Manage` | HR | S | Set salaries and HR payroll settings, loans, adjustments; build and delete draft payroll runs |
| `Payroll.Approve` | HR | S | Approve a payroll run and pay it (posts the expense) |

### Reports

| Code | Module | S | Description |
|---|---|---|---|
| `Dashboard.View` | REPORTS | | Dashboards (figures limited by the other permissions) |
| `Reports.Sales` | REPORTS | | Sales reports |
| `Reports.Purchases` | REPORTS | | Purchase reports |
| `Reports.Inventory` | REPORTS | | Stock reports (values need `Inventory.ViewValuation`) |
| `Reports.Finance` | REPORTS | S | Ageing, cash book, profit figures |
| `Reports.Tax` | REPORTS | S | Tax reports (TAX-10) |
| `Reports.Export` | REPORTS | | Export reports to Excel/PDF |

**Total:** 91 permissions. A seed test asserts that every code here exists in the Application layer's `[RequiresPermission]` attributes and vice versa.

---

## 3. System role matrix (seed for `SystemRoleTemplatePermission`)

`✓` granted · blank not granted. Owner holds **every** permission and is not listed per row.

| Permission | Manager | Accountant | Sales | Cashier | Storekeeper |
|---|---|---|---|---|---|
| `Activity.View` | ✓ | ✓ | ✓ | ✓ | ✓ |
| `Activity.Edit` | ✓ | | | | |
| `Subscription.View` | | | | | |
| `Data.Export` | | | | | |
| `Users.View` | ✓ | | | | |
| `Users.Manage` | ✓ | | | | |
| `Roles.View` | ✓ | | | | |
| `Roles.Manage` | | | | | |
| `Branches.View` | ✓ | ✓ | ✓ | ✓ | ✓ |
| `Branches.Manage` | ✓ | | | | |
| `Warehouses.View` | ✓ | ✓ | ✓ | ✓ | ✓ |
| `Warehouses.Manage` | ✓ | | | | ✓ |
| `Settings.View` | ✓ | ✓ | | | |
| `Settings.Manage` | | | | | |
| `Audit.View` | | | | | |
| `Products.View` | ✓ | ✓ | ✓ | ✓ | ✓ |
| `Products.Manage` | ✓ | | | | ✓ |
| `Products.ManagePrices` | ✓ | | | | |
| `Products.ViewCost` | ✓ | ✓ | | | |
| `Customers.View` | ✓ | ✓ | ✓ | ✓ | |
| `Customers.Manage` | ✓ | ✓ | ✓ | | |
| `Customers.ManageCreditLimit` | ✓ | ✓ | | | |
| `Suppliers.View` | ✓ | ✓ | | | ✓ |
| `Suppliers.Manage` | ✓ | ✓ | | | |
| `Taxes.View` | ✓ | ✓ | ✓ | ✓ | |
| `Taxes.Manage` | | ✓ | | | |
| `Invoices.View` | ✓ | ✓ | ✓ | ✓ | |
| `Invoices.Create` | ✓ | | ✓ | ✓ | |
| `Invoices.Issue` | ✓ | | ✓ | ✓ | |
| `Invoices.Cancel` | ✓ | ✓ | | | |
| `Invoices.EditPrice` | ✓ | | ✓ | | |
| `Invoices.Discount` | ✓ | | | | |
| `Invoices.OverrideCreditLimit` | ✓ | | | | |
| `Returns.Create` | ✓ | | ✓ | | |
| `Returns.Post` | ✓ | ✓ | ✓ | | |
| `CreditNotes.View` | ✓ | ✓ | ✓ | | |
| `CreditNotes.Issue` | ✓ | ✓ | | | |
| `CustomerCredit.Apply` | ✓ | ✓ | ✓ | | |
| `SalesOrders.View` | ✓ | ✓ | ✓ | | ✓ |
| `SalesOrders.Manage` | ✓ | | ✓ | | |
| `SalesOrders.Confirm` | ✓ | | ✓ | | |
| `Pos.Use` | ✓ | | ✓ | ✓ | |
| `Inventory.View` | ✓ | ✓ | ✓ | ✓ | ✓ |
| `Inventory.ViewValuation` | ✓ | ✓ | | | |
| `Inventory.Transfer` | ✓ | | | | ✓ |
| `Inventory.Adjust` | ✓ | | | | ✓ |
| `Inventory.Count` | ✓ | | | | ✓ |
| `Inventory.Approve` | ✓ | ✓ | | | |
| `Inventory.OpeningBalance` | | | | | |
| `Inventory.AllowNegative` | | | | | |
| `PurchaseOrders.View` | ✓ | ✓ | | | ✓ |
| `PurchaseOrders.Manage` | ✓ | | | | |
| `PurchaseOrders.Approve` | ✓ | | | | |
| `PurchaseInvoices.View` | ✓ | ✓ | | | |
| `PurchaseInvoices.Manage` | ✓ | ✓ | | | |
| `PurchaseInvoices.Post` | ✓ | ✓ | | | |
| `PurchaseReturns.Manage` | ✓ | ✓ | | | |
| `PurchaseReturns.Post` | ✓ | ✓ | | | |
| `Payments.View` | ✓ | ✓ | ✓ | ✓ | |
| `Payments.Receive` | ✓ | ✓ | ✓ | ✓ | |
| `Payments.Disburse` | ✓ | ✓ | | | |
| `Payments.Allocate` | ✓ | ✓ | | | |
| `Payments.Refund` | ✓ | ✓ | | | |
| `Payments.Void` | | ✓ | | | |
| `Accounts.View` | ✓ | ✓ | | | |
| `Accounts.Manage` | | ✓ | | | |
| `Expenses.View` | ✓ | ✓ | | | |
| `Expenses.Manage` | ✓ | ✓ | | | |
| `Income.View` | ✓ | ✓ | | | |
| `Income.Manage` | ✓ | ✓ | | | |
| `OnlinePayments.View` | ✓ | ✓ | ✓ | | |
| `OnlinePayments.Initiate` | ✓ | ✓ | ✓ | ✓ | |
| `OnlinePayments.ManageGateway` | | | | | |
| `OnlinePayments.Refund` | | ✓ | | | |
| `Employees.View` | ✓ | ✓ | | | |
| `Employees.Manage` | ✓ | | | | |
| `Leaves.View` | ✓ | | | | |
| `Leaves.Manage` | ✓ | | | | |
| `Leaves.Approve` | ✓ | | | | |
| `Attendance.View` | ✓ | | | | |
| `Attendance.Manage` | ✓ | | | | |
| `Payroll.View` | | ✓ | | | |
| `Payroll.Manage` | | ✓ | | | |
| `Payroll.Approve` | | ✓ | | | |
| `Dashboard.View` | ✓ | ✓ | ✓ | | ✓ |
| `Reports.Sales` | ✓ | ✓ | ✓ | | |
| `Reports.Purchases` | ✓ | ✓ | | | |
| `Reports.Inventory` | ✓ | ✓ | | | ✓ |
| `Reports.Finance` | ✓ | ✓ | | | |
| `Reports.Tax` | | ✓ | | | |
| `Reports.Export` | ✓ | ✓ | | | |

### 3.1 Role defaults

| Role | Branch scope (BRN-3) | `MaxDiscountPercent` (INV-8) | Notes |
|---|---|---|---|
| Owner | All (always) | unlimited | All permissions; owner-only operations (P-2) |
| Manager | All | 20 | Sensitive owner-level items left to the Owner: `Settings.Manage`, `Audit.View`, `Data.Export`, `Roles.Manage`, `Inventory.OpeningBalance`, `Inventory.AllowNegative`, gateway setup |
| Accountant | All | 0 | Approves adjustments; read-only on stock (no Transfer/Adjust/Count) |
| Sales | Assigned | 10 | No cost visibility |
| Cashier | Assigned (one, BRN-9) | 5 | No price editing; discount within the limit only |
| Storekeeper | Assigned | 0 | No financial totals (no `ViewCost`, no `ViewValuation`, no invoice access) |

All discount limits are seed values; the Owner edits them on the role copy.

---

## 4. Open items

| # | Item | Proposed handling |
|---|---|---|
| O-1 | **Storekeeper and purchase receipts.** v1 has no separate goods-receipt document: stock comes in when a Purchase Invoice is posted (PUR-3), and that document shows money. The Storekeeper therefore cannot receive goods in v1. | Accept for v1: Accountant/Manager posts. Backlog: a `GoodsReceipt` document (quantities only) linked to the PO, with the invoice matched later. |
| O-2 | **Rules ACT-2 vs SUB-2.** ACT-2 seeds a Trial subscription at registration; SUB-2 starts the Trial at approval. | `Modules.md` §4 follows SUB-2 (created on approval), because a pending Activity cannot use transactional modules anyway (ACT-4) and the 14 days should not run during review. Needs a one-line change note to ACT-2 if approved. |
