# Business Management Platform: ERD v2.0

**Status:** Approved 2026-10-04 (Project Plan v2.0, task 0.3). E-3 recorded as CN-001.
**Inputs:** Business Rules v1.0 final (§15 impacts, §16 settings), Architecture v1.0 (AR-n).
**Note:** ERD v1.0 was not available when this was written. This document is a complete model, not a delta. Where ERD v1.0 names were known from the Rules (`ActivityMembership`, `BaseUnitId`, `StockBalance.LocationId`), they are kept (Rules §15.11).
**Conventions:** `E-n` = ERD decision. Rule IDs (`INV-3`) cite the rule that a column or constraint exists for.

---

## 1. Conventions

### 1.1 Type shorthand

| Shorthand | SQL Server type | Used for |
|---|---|---|
| `guid` | `uniqueidentifier` | All keys (AR-8), sequential generation |
| `money` | `decimal(18,3)` | Amounts, totals, prices (D7) |
| `cost` | `decimal(18,6)` | Unit cost and average cost only (**E-3**) |
| `qty` | `decimal(18,3)` | Quantities (base or document unit) |
| `factor` | `decimal(18,6)` | Unit conversion factors |
| `rate` | `decimal(9,4)` | Tax rates (`5.0000` = 5%) |
| `str(n)` | `nvarchar(n)` | Text (Arabic-safe) |
| `code` | `nvarchar(30)` | Codes and document prefixes |
| `enum` | `nvarchar(32)` | Enums stored as strings (AR-24) |
| `utc` | `datetime2(3)` | Instants, always UTC (GEN-3) |
| `date` | `date` | Business dates in the Activity's zone |
| `json` | `nvarchar(max)` | JSON payloads (`ISJSON` check) |
| `rv` | `rowversion` | Optimistic concurrency (GEN-9) |
| `?` after a type | NULL allowed | Everything else is NOT NULL |

### 1.2 Base columns (not repeated in the tables below)

| Group | Columns | Applies to |
|---|---|---|
| **Entity** | `Id guid PK`, `CreatedAtUtc utc`, `CreatedBy guid`, `UpdatedAtUtc utc?`, `UpdatedBy guid?` | Every table, except where marked *append-only* (no `Updated*`) or *link* (no `Id`, composite PK) |
| **Tenant** | `ActivityId guid` + **alternate key `(ActivityId, Id)`** | Every table in sections 4–10 marked **[T]** |
| **Version** | `RowVersion rv` | Tables marked **[RV]** |

`CreatedBy`/`UpdatedBy` and other "…By" user columns hold the Identity user id **without** an FK: users are never deleted (USR-5), and the FK would add cascade paths to every table for no protection.

### 1.3 Decisions

| ID | Decision | Why |
|---|---|---|
| E-1 | **Clustering:** on tenant tables the PK `(Id)` is non-clustered and the alternate key `(ActivityId, Id)` is **clustered**. A tenant's rows sit together, and every composite FK lookup is a clustered seek. | Performance of the D4 layout |
| E-2 | **Composite FKs:** every FK from one **[T]** table to another is `(ActivityId, XId) → (ActivityId, Id)`. FKs to platform tables (Plan, Module, Permission, Currency, Country, TaxTemplate, PaymentGateway, AspNetUsers) are single-column. | GEN-2, R2 |
| E-3 | **Unit cost precision:** `UnitCost` and `AverageCost` are `decimal(18,6)`. Totals (`TotalCost`, invoice and stock values) are `money` (3 dp), rounded through `Money`. Weighted average at 3 dp drifts after many receipts. **This refines D7 and needs a change note.** | STK-14, R8 |
| E-4 | **Uniqueness standard (GEN-10):** business codes (`Code`, document numbers, `RegistrationNumber`) are unique **including inactive rows**, so reactivating a record can never collide. Filtered unique indexes are used for (a) nullable columns (`WHERE X IS NOT NULL`) and (b) "only one active X" rules (`WHERE Status IN (…)`). The test for R12 is: create → deactivate → reuse code is **rejected**; nullable SKU/barcode may repeat as NULL. | GEN-10, R12 |
| E-5 | **Nullable key parts** in unique keys use a persisted computed column with a sentinel: `LocationKey AS ISNULL(LocationId, '00000000-0000-0000-0000-000000000000') PERSISTED`. Same for `BranchKey` in `DocumentSequence`. | Rules §15.12 |
| E-6 | **Delete behaviour:** all FKs are `NO ACTION`, except document → its own lines (`Invoice → InvoiceItem`, …), which cascade so that deleting a Draft removes its lines. Non-draft documents cannot be deleted (application rule + §13.3). | GEN-5, GEN-6 |
| E-7 | **Status enums** are strings with a `CHECK (Status IN (…))` constraint generated from the C# enum. | Readable data, safe migrations |
| E-8 | **Snapshots:** every issued document line copies prices, discounts, tax id/type/rate/amount, unit and conversion factor, and description. The header copies customer/supplier name, tax number and address. Nothing on an issued document is recomputed from master data. | INV-7, TAX-6, MST-6 |

### 1.4 Schemas

| Schema | Contents |
|---|---|
| `identity` | ASP.NET Core Identity tables (Guid keys) |
| `platform` | Activities, plans, modules, subscriptions, settings, tax catalogue, gateways, permissions |
| `core` | Branches, warehouses, master data, settings per Activity, numbering, attachments |
| `inventory` | Balances, movements, transfers, adjustments, counts, reservations |
| `sales` | Orders, invoices, returns, credit notes, customer credit |
| `purchasing` | Purchase orders, purchase invoices, purchase returns, supplier credit |
| `finance` | Accounts, payments, allocations, expenses, income, online payments |
| `audit` | Audit log |
| `ops` | Jobs, outbox, idempotency, data-protection keys |

---

## 2. Overview

```text
platform ─ Activity ─┬─ ActivitySettings (1:1)
                     ├─ ActivityMembership ─┬─ ActivityMembershipRole ─ Role ─ RolePermission ─ Permission ─ Module
                     │                      └─ ActivityMembershipBranch ─ Branch
                     ├─ Subscription ─ Plan ─┬─ PlanModule ─ Module ─ ModuleDependency
                     │                       └─ PlanLimit ─ LimitDefinition
                     ├─ ActivityModule, ActivityLimitOverride
                     │
core      Branch ─ Warehouse ─ WarehouseLocation
          Product ─┬─ ProductUnit ─ Unit          Customer, Supplier, Category (tree)
                   └─ ProductPrice               Tax ─ TaxRateVersion | TaxTemplate ─ TaxTemplateRate
inventory StockBalance (Warehouse, Location?, Product)   StockValuation (Warehouse, Product)
          StockMovement ──ref──► any stock document
          StockTransfer, StockAdjustment, StockCount, StockReservation
sales     SalesOrder → Invoice ─ InvoiceItem ◄─ SalesReturnItem ─ SalesReturn → CreditNote
          CustomerCreditEntry
purchasing PurchaseOrder → PurchaseInvoice ─ PurchaseInvoiceItem ◄─ PurchaseReturnItem
          SupplierCreditEntry
finance   Payment ─ PaymentAllocation ─► Invoice | PurchaseInvoice
          FinancialAccount ─ AccountTransaction     Expense, Income
          ActivityPaymentGateway ─ OnlinePaymentTransaction ─ PaymentWebhookEvent
```

---

## 3. Identity and platform

### 3.1 `identity.AspNetUsers` (Identity, extended)

| Column | Type | Notes |
|---|---|---|
| (Identity columns) | | Guid key, normalized email unique |
| `FullName` | `str(200)` | |
| `PreferredCulture` | `str(10)` | `ar-OM` / `en-US` |
| `LastActiveActivityId` | `guid?` | Default Activity on sign-in |
| `Status` | `enum` | Active, Disabled |

Platform Admin is the Identity role `PlatformAdmin` (2FA required, AR-31). Activity roles are **not** Identity roles.

### 3.2 Reference data

| Table | Columns | Keys |
|---|---|---|
| `platform.Country` | `Code char(2) PK`, `NameKey str(100)`, `DefaultCurrencyCode char(3)`, `DefaultTimeZone str(64)` | |
| `platform.Currency` | `Code char(3) PK`, `DecimalPlaces tinyint`, `Symbol str(10)` | OMR = 3 (GEN-4) |

### 3.3 `platform.Activity`

The tenant root. Its `Id` is the `ActivityId` of every **[T]** row. **[RV]**

| Column | Type | Notes |
|---|---|---|
| `Name`, `NameAr` | `str(200)`, `str(200)?` | |
| `RegistrationNumber` | `str(50)` | **Unique platform-wide** (ACT-11) |
| `TaxNumber` | `str(50)?` | Format-validated (ACT-11) |
| `CountryCode` | `char(2)` | FK Country |
| `CurrencyCode` | `char(3)` | FK Currency; fixed in v1 (INV-12) |
| `TimeZone` | `str(64)` | IANA id, for `IActivityCalendar` |
| `DefaultCulture` | `str(10)` | |
| `Status` | `enum` | Draft, PendingApproval, Active, Suspended, Cancelled, Archived, Rejected (§15.6) |
| `StatusReason` | `str(500)?` | Required for Rejected/Suspended/Cancelled (CHECK) |
| `SuspensionSource` | `enum?` | Admin, SubscriptionExpiry (ACT-7: auto-suspension lifts on renewal) |
| `ApprovedAtUtc`, `ApprovedBy` | `utc?`, `guid?` | |
| `CancelledAtUtc` | `utc?` | |
| `ExportWindowEndsAtUtc` | `utc?` | Set at cancellation from `Cancellation.ExportWindowDays` (ACT-9) |
| `ArchivedAtUtc` | `utc?` | |
| `TrialUsedAtUtc` | `utc?` | Trial once per Activity (SUB-3) |

### 3.4 `core.ActivitySettings` (1:1, PK = `ActivityId`) **[RV]**

| Column | Type | Default | Rule |
|---|---|---|---|
| `PricesIncludeTax` | `bit` | 0 | TAX-4 |
| `PricesIncludeTaxLockedAtUtc` | `utc?` | | Set on first issued invoice; a trigger rejects changing `PricesIncludeTax` when set (plan 6.2) |
| `AllowNegativeStock` | `bit` | 0 | STK-11 |
| `AllowSelfApproval` | `bit` | 0 | ROL-5 |
| `StockCountMode` | `enum` | Recompute | CNT-2 (Recompute, Freeze) |
| `ReturnWindowDays` | `int?` | NULL = unlimited | RET-7 |
| `DefaultPaymentTermDays` | `int` | 0 | INV-11 |
| `InvoiceFooterText`, `InvoiceFooterTextAr` | `str(1000)?` | | Print |
| `LogoAttachmentId` | `guid?` | | |

### 3.5 Membership and access

**`platform.ActivityMembership`** **[T]**

| Column | Type | Notes |
|---|---|---|
| `UserId` | `guid` | FK AspNetUsers |
| `Status` | `enum` | Active, Inactive (USR-5) |
| `IsOwner` | `bit` | USR-2 |
| `IsPrimaryOwner` | `bit` | CHECK: `IsPrimaryOwner = 1 ⇒ IsOwner = 1` |
| `BranchScope` | `enum` | All, Assigned (BRN-3) |
| `DefaultBranchId` | `guid?` | FK Branch (BRN-9) |
| `PermissionVersion` | `int` | Incremented on any role/permission change (ROL-7) |
| `DeactivatedAtUtc`, `DeactivatedBy` | `utc?`, `guid?` | |

Keys: unique `(ActivityId, UserId)`; filtered unique `(ActivityId) WHERE IsPrimaryOwner = 1` (exactly one Primary Owner). "At least one active Owner" (USR-2) is checked under `UPDLOCK` in the service.

**`platform.ActivityMembershipRole`** **[T]** (assignment history, never deleted, §13.3)

| Column | Type | Notes |
|---|---|---|
| `MembershipId`, `RoleId` | `guid`, `guid` | Composite FKs |
| `AssignedAtUtc`, `AssignedBy` | `utc`, `guid` | |
| `RemovedAtUtc`, `RemovedBy` | `utc?`, `guid?` | |

Filtered unique `(ActivityId, MembershipId, RoleId) WHERE RemovedAtUtc IS NULL`.

**`platform.ActivityMembershipBranch`** **[T]** *link*: PK `(ActivityId, MembershipId, BranchId)`. Used when `BranchScope = Assigned` (BRN-3, Rules §15.1).

**`platform.Invitation`** **[T]**

| Column | Type | Notes |
|---|---|---|
| `Email` | `str(256)` | Normalized |
| `TokenHash` | `binary(32)` | SHA-256 of the single-use token; unique |
| `Status` | `enum` | Pending, Accepted, Revoked, Expired (USR-4) |
| `ExpiresAtUtc` | `utc` | From `Invite.ExpiryDays` |
| `AcceptedByUserId`, `AcceptedAtUtc` | `guid?`, `utc?` | |
| `BranchScope` | `enum` | Applied on acceptance |

`platform.InvitationRole` *link* `(ActivityId, InvitationId, RoleId)`; `platform.InvitationBranch` *link* `(ActivityId, InvitationId, BranchId)`. Filtered unique `(ActivityId, Email) WHERE Status = 'Pending'`.

### 3.6 Roles and permissions

| Table | Columns | Keys / rules |
|---|---|---|
| `platform.Module` | `Code code PK`, `NameKey str(100)`, `IsCore bit`, `SortOrder int` | PLN-5 |
| `platform.ModuleDependency` | `ModuleCode`, `DependsOnModuleCode` | PK both; CHECK not equal; acyclic (seed test) (PLN-4) |
| `platform.Permission` | `Code str(100) PK`, `ModuleCode`, `NameKey`, `IsSensitive bit` | Code `<Module>.<Action>` (ROL-3/4) |
| `platform.SystemRoleTemplate` | `Key code PK`, `NameKey`, `DefaultBranchScope enum`, `MaxDiscountPercent decimal(5,2)?` | Owner, Manager, Accountant, Sales, Cashier, Storekeeper |
| `platform.SystemRoleTemplatePermission` | `TemplateKey`, `PermissionCode` | PK both |
| `platform.Role` **[T]** | `Code code`, `Name str(100)`, `NameAr str(100)?`, `IsSystemRole bit`, `SystemRoleKey code?`, `MaxDiscountPercent decimal(5,2)?`, `Status enum (Active, Inactive)` | Unique `(ActivityId, Code)`; filtered unique `(ActivityId, SystemRoleKey) WHERE SystemRoleKey IS NOT NULL`; system roles cannot be deleted; roles in use only deactivated (ROL-8) |
| `platform.RolePermission` **[T]** *link* | `RoleId`, `PermissionCode` | PK `(ActivityId, RoleId, PermissionCode)` |

`MaxDiscountPercent` is the role discount limit (INV-8). Effective limit = maximum across the member's active roles; `Invoices.Discount` removes the limit.

### 3.7 Plans, modules, limits, subscriptions

| Table | Columns | Keys / rules |
|---|---|---|
| `platform.Plan` | `Code code`, `Name str(100)`, `IsTrial bit`, `TrialDays int?`, `BillingCycle enum (Monthly, Yearly)`, `Price money`, `CurrencyCode`, `IsPublic bit`, `Status enum` | Unique `Code`; CHECK `IsTrial = 1 ⇒ TrialDays > 0` (CFG-2) |
| `platform.PlanModule` *link* | `PlanId`, `ModuleCode` | PK both (PLN-1) |
| `platform.LimitDefinition` | `Key code PK`, `NameKey`, `Unit enum (Count, Megabytes)` | MAX_USERS, MAX_BRANCHES, MAX_WAREHOUSES, MAX_PRODUCTS, MAX_INVOICES_MONTH, MAX_STORAGE |
| `platform.PlanLimit` *link* | `PlanId`, `LimitKey`, `Value bigint?` | PK both; NULL or −1 = unlimited (PLN-7) |
| `platform.ActivityModule` **[T]** *link* | `ModuleCode`, `IsEnabled bit`, `Source enum (Plan, AdminOverride, System)`, `Reason str(500)?`, `ChangedAtUtc utc`, `ChangedBy guid` | PK `(ActivityId, ModuleCode)`; CHECK `Source = 'AdminOverride' ⇒ Reason IS NOT NULL` (PLN-2/3) |
| `platform.ActivityLimitOverride` **[T]** *link* | `LimitKey`, `Value bigint?`, `Reason str(500)`, `ExpiresAtUtc utc?` | PK `(ActivityId, LimitKey)` |
| `platform.Subscription` **[T][RV]** | `PlanId`, `Status enum (Trial, Active, GracePeriod, Expired, Cancelled)`, `StartAtUtc utc`, `EndAtUtc utc`, `GraceEndsAtUtc utc?`, `AutoRenew bit`, `PendingPlanId guid?` (downgrade at cycle end, SUB-7), `CancelledAtUtc utc?`, `ExpiredAtUtc utc?` | Filtered unique `(ActivityId) WHERE Status IN ('Trial','Active','GracePeriod')` (SUB-1); CHECK `EndAtUtc > StartAtUtc` |
| `platform.SubscriptionExtension` **[T]** *append-only* | `SubscriptionId`, `Days int`, `Reason str(500)` | SUB-10 |
| `platform.SubscriptionCharge` **[T][RV]** | `SubscriptionId`, `PlanId`, `Amount money`, `PeriodStartUtc`, `PeriodEndUtc`, `Status enum (Pending, Paid, Failed, Cancelled)`, `ProviderReference str(100)?`, `PaidAtUtc utc?` | Platform billing for SUB-2/SUB-4; idempotent on `ProviderReference` (filtered unique) |

### 3.8 Settings and tax catalogue (Rules §16)

| Table | Columns | Keys / rules |
|---|---|---|
| `platform.PlatformSetting` | `Key str(100) PK`, `ValueType enum (Int, Decimal, Bool, String)`, `Value str(400)`, `DefaultValue str(400)`, `MinValue str(50)?`, `MaxValue str(50)?`, `DescriptionKey str(100)` | CFG-1; changes audited |
| `platform.TaxTemplate` | `CountryCode`, `Code code`, `NameKey`, `TaxType enum (Standard, ZeroRated, Exempt)`, `Status enum` | Unique `(CountryCode, Code)` (CFG-4) |
| `platform.TaxTemplateRate` | `TaxTemplateId`, `Rate rate`, `EffectiveFrom date`, `EffectiveTo date?` | Unique `(TaxTemplateId, EffectiveFrom)`; CHECK `EffectiveTo > EffectiveFrom`; no overlaps (service + test); `Rate = 0` for ZeroRated/Exempt |

### 3.9 Payment gateways (platform)

`platform.PaymentGateway`: `Code code` unique (`THAWANI`), `Name`, `Status`, `SupportsRefund bit`.

---

## 4. Core business data

### 4.1 Branches and warehouses

| Table | Columns | Keys / rules |
|---|---|---|
| `core.Branch` **[T]** | `Code code`, `Name str(200)`, `NameAr str(200)?`, `IsMain bit`, `Status enum (Active, Inactive)`, `Phone str(30)?`, `AddressLine str(300)?`, `City str(100)?` | Unique `(ActivityId, Code)` (BRN-2); filtered unique `(ActivityId) WHERE IsMain = 1` (BRN-1); CHECK `IsMain = 1 ⇒ Status = 'Active'` |
| `core.Warehouse` **[T]** | `BranchId`, `Code code`, `Name str(200)`, `NameAr str(200)?`, `Status enum`, `AllowNegativeStock bit?` (NULL = inherit Activity setting, STK-11), `IsFrozen bit` (count Freeze mode, CNT-2) | Unique `(ActivityId, Code)`; each warehouse in one branch (BRN-6) |
| `core.WarehouseLocation` **[T]** | `WarehouseId`, `Code code`, `Name str(100)`, `Status enum` | Unique `(ActivityId, WarehouseId, Code)` |

### 4.2 Units, categories, taxes

| Table | Columns | Keys / rules |
|---|---|---|
| `core.Unit` **[T]** | `Code code`, `Name str(50)`, `NameAr str(50)?`, `AllowsFraction bit`, `Status enum` | Unique `(ActivityId, Code)`. Tenant-owned, seeded on Activity creation (**E-9**) |
| `core.Category` **[T]** | `ParentId guid?`, `Code code?`, `Name str(100)`, `NameAr str(100)?`, `Status enum` | Self composite FK; filtered unique `(ActivityId, Code) WHERE Code IS NOT NULL`; cycles rejected in service (MST-7) |
| `core.Tax` **[T]** | `Code code`, `Name str(100)`, `NameAr str(100)?`, `TaxType enum (Standard, ZeroRated, Exempt)`, `TaxTemplateId guid?`, `Status enum` | Unique `(ActivityId, Code)`; linked taxes take rates from the catalogue (CFG-5); in use → deactivate only (TAX-8) |
| `core.TaxRateVersion` **[T]** | `TaxId`, `Rate rate`, `EffectiveFrom date`, `EffectiveTo date?` | Only for taxes with `TaxTemplateId IS NULL` (service rule); unique `(ActivityId, TaxId, EffectiveFrom)` (TAX-7) |
| `core.TaxExemptionReason` **[T]** | `Code code`, `Text str(300)`, `TextAr str(300)?`, `Status enum` | Unique `(ActivityId, Code)` (TAX-3) |

### 4.3 Customers and suppliers

**`core.Customer`** **[T][RV]**

| Column | Type | Notes |
|---|---|---|
| `Code` | `code` | Unique `(ActivityId, Code)` (MST-1) |
| `Name`, `NameAr` | `str(200)`, `str(200)?` | |
| `CustomerType` | `enum` | Individual, Business |
| `TaxNumber` | `str(50)?` | |
| `Phone`, `Email` | `str(30)?`, `str(256)?` | |
| `AddressLine`, `City` | `str(300)?`, `str(100)?` | |
| `CreditLimit` | `money?` | NULL = no limit (MST-2) |
| `PaymentTermDays` | `int?` | NULL = Activity default (INV-11) |
| `Status` | `enum` | Active, Inactive |
| `Notes` | `str(1000)?` | |

**`core.Supplier`** **[T][RV]**: same shape without `CreditLimit`; adds `BankDetails str(500)?`. Unique `(ActivityId, Code)`.

Balances are **not stored** on Customer/Supplier. They are derived from documents, allocations and the credit ledgers (section 6.5, 7.4). The Customer row is used as the lock target (`UPDLOCK`) when spending customer credit.

### 4.4 Products

**`core.Product`** **[T][RV]**

| Column | Type | Notes |
|---|---|---|
| `Sku` | `str(50)?` | Filtered unique `(ActivityId, Sku) WHERE Sku IS NOT NULL` (MST-1) |
| `Name`, `NameAr` | `str(200)`, `str(200)?` | |
| `ProductType` | `enum` | Goods, Service |
| `CategoryId` | `guid?` | |
| `BaseUnitId` | `guid` | FK Unit; locked once used in any document (MST-5) |
| `TaxId` | `guid?` | Default tax for lines |
| `TrackInventory` | `bit` | CHECK `ProductType = 'Service' ⇒ TrackInventory = 0`; locked once a movement exists (MST-4) |
| `CostMethod` | `enum` | WeightedAverage (STK-16) |
| `ReorderLevel` | `qty?` | |
| `Status` | `enum` | Active, Inactive |
| `ImageAttachmentId` | `guid?` | |

**`core.ProductUnit`** **[T]**: `ProductId`, `UnitId`, `ConversionFactor factor` (CHECK `> 0`), `Barcode str(50)?`. Unique `(ActivityId, ProductId, UnitId)`; filtered unique `(ActivityId, Barcode) WHERE Barcode IS NOT NULL` (MST-1). The base unit has a row with factor 1 (service rule + test).

**`core.ProductPrice`** **[T]**: `ProductId`, `UnitId`, `Price money` (CHECK `≥ 0`), `MinPrice money?`. Unique `(ActivityId, ProductId, UnitId)`. A `PriceListId` column is reserved for a later version (scope fence).

### 4.5 Numbering and attachments

**`core.DocumentSequence`** **[T]** (NUM-1, Rules §15.2)

| Column | Type | Notes |
|---|---|---|
| `BranchId` | `guid?` | NULL = Activity-wide |
| `BranchKey` | computed | `ISNULL(BranchId, empty guid) PERSISTED` (E-5) |
| `DocumentType` | `enum` | Invoice, CreditNote, PurchaseInvoice, SalesReturn, PurchaseReturn, SalesOrder, PurchaseOrder, Transfer, Adjustment, Count, Payment, Expense, Income |
| `Series` | `code` | Default `''` (INV-3) |
| `Year` | `smallint` | `0` = not reset yearly |
| `Prefix` | `code` | e.g. `INV-MCT-` |
| `Padding` | `tinyint` | Digits |
| `NextNumber` | `bigint` | CHECK `≥ 1` |
| `IsGapless` | `bit` | NUM-2 |

Unique `(ActivityId, BranchKey, DocumentType, Series, Year)`. Allocation is the `UPDLOCK … OUTPUT` statement in Architecture §7.

**`core.Attachment`** **[T]**: `OwnerType enum`, `OwnerId guid`, `FileName str(260)`, `ContentType str(100)`, `SizeBytes bigint`, `StoragePath str(400)`, `Sha256 binary(32)`. Index `(ActivityId, OwnerType, OwnerId)`. Polymorphic owner, so no FK; ownership is checked in the service (ISO-5). Σ `SizeBytes` counts toward `MAX_STORAGE`.

---

## 5. Inventory

### 5.1 Balances

**`inventory.StockBalance`** **[T][RV]** (quantity per location; written only by `StockPostingService`, D3)

| Column | Type | Notes |
|---|---|---|
| `WarehouseId`, `ProductId` | `guid` | |
| `LocationId` | `guid?` | |
| `LocationKey` | computed | E-5 |
| `Quantity` | `qty` | Base unit (STK-4); CHECK none (negative allowed by policy, STK-11) |
| `ReservedQuantity` | `qty` | CHECK `≥ 0` (RSV-1) |
| `AvailableQuantity` | computed | `Quantity − ReservedQuantity` (STK-5) |
| `LastMovementAtUtc` | `utc` | |

Unique `(ActivityId, WarehouseId, ProductId, LocationKey)` (Rules §15.12, R12).

**`inventory.StockValuation`** **[T][RV]** (cost per warehouse, **E-10**)

| Column | Type | Notes |
|---|---|---|
| `WarehouseId`, `ProductId` | `guid` | Unique `(ActivityId, WarehouseId, ProductId)` |
| `Quantity` | `qty` | = Σ `StockBalance.Quantity` over locations (reconciled, R7) |
| `TotalValue` | `money` | **Source of truth for stock value (CN-003).** In: `+ movement.TotalCost`; Out: `− movement.TotalCost`. Equals Σ movement `TotalCost` exactly |
| `AverageCost` | `cost` | Derived: `TotalValue ÷ Quantity` at 6 dp when `Quantity > 0`; otherwise unchanged (STK-12, 14, 15) |
| `LastInCost` | `cost?` | Used while negative (STK-12) |

**E-10:** quantity is tracked per location, but weighted-average cost is per `(Warehouse, Product)` (STK-15). Putting cost on location rows would duplicate it. The posting service updates the balance row (guarded) and the valuation row in the same transaction.

### 5.2 `inventory.StockMovement` **[T]** *append-only* (STK-1..8)

| Column | Type | Notes |
|---|---|---|
| `BranchId` | `guid` | For branch-scoped reports |
| `WarehouseId`, `LocationId`, `ProductId` | `guid`, `guid?`, `guid` | |
| `MovementType` | `enum` | PurchaseReceipt, SalesReturn, TransferIn, AdjustmentIn, OpeningBalance, StockCountIn, Sale, PurchaseReturn, TransferOut, AdjustmentOut, StockCountOut |
| `Direction` | `smallint` | +1 / −1, CHECK consistent with type (STK-4) |
| `Quantity` | `qty` | CHECK `> 0`, base unit |
| `UnitCost` | `cost` | CHECK `≥ 0` (STK-7) |
| `TotalCost` | `money` | Rules §15.9 |
| `BalanceBefore`, `BalanceAfter` | `qty` | Location balance (STK-2) |
| `AverageCostBefore`, `AverageCostAfter` | `cost` | Audit of cost changes (R8) |
| `ReferenceType` | `enum` | Invoice, SalesReturn, PurchaseInvoice, PurchaseReturn, StockTransfer, StockAdjustment |
| `ReferenceId`, `ReferenceLineId` | `guid`, `guid?` | |
| `ReversalOfMovementId` | `guid?` | Filtered unique `WHERE NOT NULL`: a movement is reversed at most once (STK-3) |
| `DocumentDate` | `date` | |
| `OccurredAtUtc` | `utc` | |

Indexes: `(ActivityId, WarehouseId, ProductId, OccurredAtUtc)`; `(ActivityId, ReferenceType, ReferenceId)`. A trigger rejects `UPDATE`/`DELETE`, and the app login has `DENY UPDATE, DELETE` (STK-3, plan 4.4).

### 5.3 Documents

All stock documents are **[T][RV]**, branch-scoped (`BranchId`), numbered from `DocumentSequence` (non-gapless, NUM-3), with unique `(ActivityId, Number)`.

**`inventory.StockTransfer`**: `Number str(40)`, `BranchId` (source branch), `SourceWarehouseId`, `DestinationWarehouseId` (CHECK `≠`, TRF-1), `Status enum (Draft, Approved, Posted, Cancelled)`, `TransferDate date`, `ApprovedAtUtc/By`, `PostedAtUtc/By`, `ReversalOfTransferId guid?` (TRF-4), `Notes str(1000)?`.
**`inventory.StockTransferItem`**: `TransferId`, `LineNo int`, `ProductId`, `UnitId`, `ConversionFactor factor`, `Quantity qty` (CHECK `> 0`), `BaseQuantity qty`, `SourceLocationId guid?`, `DestinationLocationId guid?`, `UnitCost cost?` (set at Post from the source average, STK-15).

**`inventory.StockAdjustment`**: `Number`, `BranchId`, `WarehouseId`, `Kind enum (Adjustment, OpeningBalance, Count)`, `Reason enum (Damage, Loss, Expiry, Found, Correction, Other, Opening, Count)`, `ReasonNote str(500)?`, `Status enum (Draft, Submitted, Approved, Posted, Rejected)` (ADJ-1), `StockCountId guid?`, `SubmittedAtUtc/By`, `ApprovedAtUtc/By`, `RejectedReason str(500)?`, `PostedAtUtc`. CHECK `ApprovedBy <> CreatedBy` is **not** a DB check, because `AllowSelfApproval` can permit it (ROL-5); the service enforces it.
**`inventory.StockAdjustmentItem`**: `AdjustmentId`, `LineNo`, `ProductId`, `LocationId guid?`, `UnitId`, `ConversionFactor`, `QuantityDifference qty` (signed, CHECK `≠ 0`), `BaseQuantityDifference qty`, `UnitCost cost?` (required for increases, STK-7), `Notes`.

**`inventory.StockCount`**: `Number`, `BranchId`, `WarehouseId`, `Mode enum (Recompute, Freeze)` (snapshot of the setting), `Status enum (Draft, InProgress, Submitted, Approved, Cancelled)`, `StartedAtUtc utc?`, `SubmittedAtUtc`, `ApprovedAtUtc/By`, `AdjustmentId guid?` (CNT-3). Filtered unique `(ActivityId, WarehouseId) WHERE Status IN ('Draft','InProgress','Submitted')` (CNT-4, R9b).
**`inventory.StockCountItem`**: `CountId`, `ProductId`, `LocationId guid?`, `SystemQuantityAtStart qty` (CNT-1), `CountedQuantity qty?`, `SystemQuantityAtApproval qty?`, `FinalDifference qty?` (CNT-2), `LocationKey` computed (E-5). Unique `(ActivityId, CountId, ProductId, LocationKey)`.

**`inventory.StockReservation`** **[T]** (RSV-1): `SalesOrderItemId`, `WarehouseId`, `LocationId guid?`, `ProductId`, `Quantity qty`, `Status enum (Active, Fulfilled, Released)`, `ReleasedAtUtc`. `StockBalance.ReservedQuantity` = Σ active reservations (reconciled).

---

## 6. Sales

### 6.1 `sales.SalesOrder` / `SalesOrderItem` **[T][RV]**

Order: `Number`, `BranchId`, `CustomerId`, `WarehouseId`, `Status enum (Draft, Confirmed, PartiallyInvoiced, Invoiced, Cancelled)`, `OrderDate date`, totals as on Invoice (estimates, no tax snapshot), `Notes`.
Item: `OrderId`, `LineNo`, `ProductId`, `UnitId`, `ConversionFactor`, `Quantity`, `BaseQuantity`, `UnitPrice money`, `InvoicedQuantity qty` (CHECK `≤ Quantity`).

### 6.2 `sales.Invoice` **[T][RV]** (INV-1..12)

| Column | Type | Notes |
|---|---|---|
| `BranchId` | `guid` | Branch-scoped (BRN-4) |
| `WarehouseId` | `guid?` | Header warehouse (INV-9) |
| `CustomerId` | `guid` | |
| `SalesOrderId` | `guid?` | |
| `RelatedCreditNoteId` | `guid?` | Set when the invoice is a debit adjustment (RET-6) |
| `Series` | `code` | |
| `Number` | `bigint?` | NULL while Draft (INV-1); assigned at Issue (INV-3) |
| `DisplayNumber` | `str(40)?` | Prefix + padded number |
| `Status` | `enum` | Draft, Issued, PartiallyPaid, Paid, Cancelled (Overdue is derived, §15.7) |
| `InvoiceDate`, `DueDate` | `date`, `date` | CHECK `DueDate ≥ InvoiceDate` (INV-11) |
| `IssuedAtUtc`, `IssuedBy` | `utc?`, `guid?` | |
| `CurrencyCode` | `char(3)` | INV-12 |
| `PricesIncludeTax` | `bit` | Snapshot of the setting at Issue |
| `CustomerName`, `CustomerTaxNumber`, `CustomerAddress` | `str(200)`, `str(50)?`, `str(400)?` | Snapshot (E-8) |
| `Subtotal` | `money` | Σ line net before discount |
| `DiscountTotal` | `money` | |
| `TaxableTotal`, `ZeroRatedTotal`, `ExemptTotal` | `money` | Separate for reports (TAX-2, TAX-10) |
| `TaxTotal` | `money` | Σ line tax (TAX-5) |
| `Total` | `money` | CHECK `≥ 0` |
| `PaidAmount` | `money` | Maintained only by payment posting (INV-10) |
| `CreditedAmount` | `money` | Credit notes + applied customer credit |
| `Balance` | computed persisted | `Total − PaidAmount − CreditedAmount`; CHECK `PaidAmount + CreditedAmount ≤ Total` (PAY-6) |
| `CreditLimitOverriddenBy` | `guid?` | MST-2 |
| `CancelledAtUtc`, `CancelledBy`, `CancelReason` | `utc?`, `guid?`, `str(500)?` | CHECK reason when Cancelled (INV-6) |
| `Notes` | `str(1000)?` | Printed |
| `InternalNotes` | `str(2000)?` | Editable after Issue (INV-4) |

Keys: filtered unique `(ActivityId, BranchId, Series, Number) WHERE Number IS NOT NULL` (BRN-7, INV-3). Indexes: `(ActivityId, CustomerId, Status)`, `(ActivityId, BranchId, InvoiceDate)`, `(ActivityId, Status, DueDate) INCLUDE (Balance)` for Overdue.

### 6.3 `sales.InvoiceItem` **[T]**

| Column | Type | Notes |
|---|---|---|
| `InvoiceId`, `LineNo` | `guid`, `int` | Unique `(ActivityId, InvoiceId, LineNo)` |
| `ProductId` | `guid?` | NULL for a free-text service line |
| `Description` | `str(500)` | Snapshot |
| `WarehouseId` | `guid?` | Line override (INV-9) |
| `UnitId`, `ConversionFactor` | `guid`, `factor` | Snapshot |
| `Quantity`, `BaseQuantity` | `qty`, `qty` | CHECK `Quantity > 0` (INV-2) |
| `UnitPrice` | `money` | As entered (inclusive or exclusive per header) |
| `DiscountAmount` | `money` | CHECK `≥ 0` and `≤ Quantity × UnitPrice` (INV-8) |
| `NetAmount` | `money` | Excluding tax, after discount |
| `TaxId`, `TaxType`, `TaxRate` | `guid`, `enum`, `rate` | Snapshot (TAX-6) |
| `TaxAmount` | `money` | Rounded per line (TAX-5) |
| `TaxExemptionReasonId`, `TaxExemptionReasonText` | `guid?`, `str(300)?` | CHECK required when `TaxType = 'Exempt'` (TAX-3) |
| `LineTotal` | `money` | `NetAmount + TaxAmount` |
| `UnitCost` | `cost?` | Average cost at Issue; used for returns (RET-3) and margin |
| `ReturnedQuantity` | `qty` | Updated under `UPDLOCK`; CHECK `≤ Quantity` (RET-2) |

### 6.4 Returns and credit notes

**`sales.SalesReturn`** **[T][RV]**: `Number`, `BranchId`, `InvoiceId`, `CustomerId`, `WarehouseId`, `ReturnDate date`, `Status enum (Draft, Posted)`, `Reason str(500)?`, `Subtotal`, `TaxTotal`, `Total`, `CreditNoteId guid?`, `PostedAtUtc/By`.
**`sales.SalesReturnItem`** **[T]**: `ReturnId`, `InvoiceItemId` (RET-1), `Quantity qty` (CHECK `> 0`), `BaseQuantity`, `Restock bit` (RET-3 "damaged" = 0), `LocationId guid?`, snapshot from the invoice line: `UnitPrice`, `DiscountShare money`, `NetAmount`, `TaxRate`, `TaxType`, `TaxAmount`, `LineTotal` (RET-2, TAX-9), `UnitCost cost`.

**`sales.CreditNote`** **[T][RV]** (RET-4..6)

| Column | Type | Notes |
|---|---|---|
| `BranchId`, `Series`, `Number`, `DisplayNumber` | | Own gapless sequence; filtered unique like Invoice |
| `CustomerId`, `InvoiceId` | `guid`, `guid` | |
| `SalesReturnId` | `guid?` | NULL for a price adjustment |
| `Kind` | `enum` | Return, PriceAdjustment |
| `Reason` | `str(500)?` | CHECK required for PriceAdjustment (RET-4) |
| `Status` | `enum` | Draft, Issued (no Cancelled, RET-6) |
| `IssueDate`, `IssuedAtUtc`, `IssuedBy` | | |
| `Subtotal`, `TaxableTotal`, `ZeroRatedTotal`, `ExemptTotal`, `TaxTotal`, `Total` | `money` | |
| `AppliedToInvoiceAmount` | `money` | Part that reduced the invoice balance |
| `ExcessToCreditAmount` | `money` | Part posted to `CustomerCreditEntry` (RET-5); CHECK sum = `Total` |

**`sales.CreditNoteItem`** **[T]**: `CreditNoteId`, `LineNo`, `InvoiceItemId guid?`, `Description`, `NetAmount`, `TaxId`, `TaxType`, `TaxRate`, `TaxAmount`, `LineTotal`.

A "debit adjustment" (RET-6) is a new Invoice; `Invoice.RelatedCreditNoteId guid?` links it. No separate DebitNote table in v1.

### 6.5 `sales.CustomerCreditEntry` **[T]** *append-only* (Rules §15.3)

| Column | Type | Notes |
|---|---|---|
| `CustomerId` | `guid` | |
| `EntryType` | `enum` | CreditNoteExcess (+), Overpayment (+), AppliedToInvoice (−), Refunded (−) |
| `Amount` | `money` | Signed; CHECK sign matches type |
| `CreditNoteId`, `PaymentId`, `InvoiceId` | `guid?` | Source/target; CHECK exactly the ones the type needs |
| `EntryDate` | `date` | |

Available credit = Σ `Amount`. Spending takes `UPDLOCK` on the Customer row, then checks Σ ≥ spend (R22).

---

## 7. Purchasing

| Table | Columns | Keys / rules |
|---|---|---|
| `purchasing.PurchaseOrder` **[T][RV]** | `Number`, `BranchId`, `SupplierId`, `WarehouseId?`, `Status enum (Draft, Approved, PartiallyReceived, Received, Closed, Cancelled)`, `OrderDate`, `ExpectedDate date?`, totals, `ApprovedAtUtc/By` | PUR-1 |
| `purchasing.PurchaseOrderItem` **[T]** | `OrderId`, `LineNo`, `ProductId`, `UnitId`, `ConversionFactor`, `Quantity`, `BaseQuantity`, `UnitCost cost`, `ReceivedQuantity qty` (CHECK `≥ 0`) | |
| `purchasing.PurchaseInvoice` **[T][RV]** | `BranchId`, `Series`, `Number bigint?`, `DisplayNumber`, `SupplierId`, `SupplierInvoiceNumber str(50)`, `SupplierInvoiceDate date`, `WarehouseId guid?`, `PurchaseOrderId guid?`, `Status enum (Draft, Posted)`, `InvoiceDate`, `DueDate`, supplier snapshot, `Subtotal`, `DiscountTotal`, `TaxableTotal`, `ZeroRatedTotal`, `ExemptTotal`, `TaxTotal` (input tax), `Total`, `PaidAmount`, `CreditedAmount`, `Balance` (computed), `PostedAtUtc/By` | Unique `(ActivityId, SupplierId, SupplierInvoiceNumber)` (PUR-5); gapless filtered unique `(ActivityId, BranchId, Series, Number)` (NUM-2); immutable after Post (PUR-2) |
| `purchasing.PurchaseInvoiceItem` **[T]** | `PurchaseInvoiceId`, `LineNo`, `ProductId?`, `Description`, `WarehouseId?`, `UnitId`, `ConversionFactor`, `Quantity`, `BaseQuantity`, `UnitCost cost`, `DiscountAmount`, `NetAmount`, `TaxId`, `TaxType`, `TaxRate`, `TaxAmount`, `LineTotal`, `ReturnedQuantity`, `PurchaseOrderItemId guid?` | CHECK `ReturnedQuantity ≤ Quantity` (PUR-4) |
| `purchasing.PurchaseReturn` **[T][RV]** | `Number`, `BranchId`, `PurchaseInvoiceId`, `SupplierId`, `WarehouseId`, `ReturnDate`, `Status enum (Draft, Posted)`, `Reason`, totals | |
| `purchasing.PurchaseReturnItem` **[T]** | `ReturnId`, `PurchaseInvoiceItemId`, `Quantity`, `BaseQuantity`, `LocationId?`, snapshot `UnitCost`, `NetAmount`, `TaxRate`, `TaxAmount`, `LineTotal` | |
| `purchasing.SupplierCreditEntry` **[T]** *append-only* | Same shape as `CustomerCreditEntry` with `SupplierId`, `PurchaseReturnId?`, `PurchaseInvoiceId?` | Rules §15.3, §15.10 |

---

## 8. Finance

### 8.1 Accounts

**`finance.FinancialAccount`** **[T][RV]** (**E-11**: one table for cash and bank accounts, PAY-2)

| Column | Type | Notes |
|---|---|---|
| `AccountType` | `enum` | Cash, Bank |
| `BranchId` | `guid?` | NULL = Activity-wide |
| `Code`, `Name`, `NameAr` | `code`, `str(100)`, `str(100)?` | Unique `(ActivityId, Code)` |
| `BankName`, `AccountNumber`, `Iban` | `str(100)?`, `str(50)?`, `str(34)?` | CHECK required when Bank |
| `OpeningBalance` | `money` | |
| `CurrentBalance` | `money` | Maintained with each `AccountTransaction`; reconciled nightly |
| `Status` | `enum` | |

**`finance.AccountTransaction`** **[T]** *append-only*: `FinancialAccountId`, `Direction smallint (+1/−1)`, `Amount money` (CHECK `> 0`), `SourceType enum (Payment, Expense, Income, Transfer, Opening)`, `SourceId guid`, `TransactionDate date`, `BalanceAfter money`. Cash book report source (plan 7.6).

**`finance.PaymentMethod`** **[T]**: `Code`, `Name`, `NameAr?`, `Kind enum (Cash, Bank, Card, Online, Cheque, Other)`, `DefaultFinancialAccountId guid?`, `Status`. Seeded Cash, Bank, Card (ACT-2).

### 8.2 `finance.Payment` **[T][RV]** (PAY-1..9)

| Column | Type | Notes |
|---|---|---|
| `Number`, `BranchId` | | NUM-3 |
| `PaymentType` | `enum` | Receipt, Disbursement |
| `PaymentMethodId`, `MethodKind` | `guid`, `enum` | Kind snapshotted |
| `PartyType` | `enum` | Customer, Supplier, None |
| `CustomerId`, `SupplierId` | `guid?` | CHECK matches `PartyType` |
| `FinancialAccountId` | `guid?` | CHECK required unless Online/Pending (PAY-2) |
| `Amount` | `money` | CHECK `> 0` |
| `AllocatedAmount` | `money` | CHECK `≤ Amount` (PAY-6) |
| `RefundedAmount` | `money` | CHECK `≤ Amount` (PAY-8) |
| `Status` | `enum` | Pending, Successful, Failed, Cancelled, Refunded, PartiallyRefunded (PAY-3) |
| `PaymentDate` | `date` | Not in the future (PAY-9, service) |
| `Reference`, `ChequeNumber`, `ChequeDueDate` | `str(100)?`, `str(30)?`, `date?` | |
| `RefundOfPaymentId` | `guid?` | A refund is its own Disbursement (PAY-8) |
| `VoidOfPaymentId` | `guid?` | PAY-7 |
| `Reason` | `str(500)?` | CHECK required for refunds and voids |
| `OnlinePaymentTransactionId` | `guid?` | Filtered unique `WHERE NOT NULL` (one Payment per online success, OPY-5) |

**`finance.PaymentAllocation`** **[T]** *append-only* (PAY-6)

| Column | Type | Notes |
|---|---|---|
| `PaymentId` | `guid` | |
| `TargetType` | `enum` | SalesInvoice, PurchaseInvoice |
| `InvoiceId`, `PurchaseInvoiceId` | `guid?` | CHECK exactly one, matching `TargetType` |
| `Amount` | `money` | Signed: a reversal is a negative entry referencing `ReversalOfAllocationId` |
| `ReversalOfAllocationId` | `guid?` | Filtered unique `WHERE NOT NULL` |
| `AllocatedAtUtc` | `utc` | |

`Σ allocations ≤ Payment.Amount` and `≤ invoice Balance` are checked under `UPDLOCK` on the payment and the invoice, and backed by the CHECKs on `AllocatedAmount` and `Invoice.Balance` (R22).

### 8.3 Expenses and income

| Table | Columns |
|---|---|
| `finance.ExpenseCategory` / `finance.IncomeCategory` **[T]** | `Code`, `Name`, `NameAr?`, `Status`; unique `(ActivityId, Code)` |
| `finance.Expense` **[T][RV]** | `Number`, `BranchId`, `CategoryId`, `SupplierId?`, `FinancialAccountId`, `ExpenseDate`, `NetAmount`, `TaxId?`, `TaxType?`, `TaxRate?`, `TaxAmount` (input tax, TAX-10), `Total`, `Status enum (Draft, Posted, Voided)`, `VoidReason?`, `Description` |
| `finance.Income` **[T][RV]** | Same shape with `CustomerId?` and output tax fields |

### 8.4 Online payments (OPY-1..8)

**`finance.ActivityPaymentGateway`** **[T][RV]**: `PaymentGatewayId`, `Mode enum (Test, Live)`, `PublishableKey str(200)?`, `SecretKeyProtected nvarchar(max)`, `WebhookSecretProtected nvarchar(max)` (Data Protection, AR-30; never mapped to a DTO), `Status enum`, `FinancialAccountId` (where online receipts post). Unique `(ActivityId, PaymentGatewayId)`.

**`finance.OnlinePaymentTransaction`** **[T][RV]**

| Column | Type | Notes |
|---|---|---|
| `ActivityPaymentGatewayId`, `PaymentGatewayId` | `guid`, `guid` | The second is denormalized for the unique key below |
| `InvoiceId` | `guid` | |
| `Amount`, `CurrencyCode` | `money`, `char(3)` | Must match the webhook (OPY-3) |
| `Reference` | `str(64)` | Ours, sent to the provider; **unique platform-wide** |
| `ProviderSessionId` | `str(100)?` | |
| `ProviderTransactionId` | `str(100)?` | Filtered unique `(PaymentGatewayId, ProviderTransactionId)` (OPY-4) |
| `Status` | `enum` | Initiated, Pending, Succeeded, Failed, Cancelled, Expired, Refunded |
| `ExpiresAtUtc`, `LastQueriedAtUtc` | `utc`, `utc?` | OPY-6 |
| `PaymentId` | `guid?` | Set on success (OPY-5) |

**`finance.PaymentWebhookEvent`** *append-only*, **not [T]** (**E-12**)

| Column | Type | Notes |
|---|---|---|
| `PaymentGatewayId` | `guid` | |
| `ProviderEventId` | `str(100)` | Unique `(PaymentGatewayId, ProviderEventId)`: the idempotency gate (OPY-4, R24) |
| `ActivityId` | `guid?` | Resolved from `Reference`; NULL if unknown |
| `OnlinePaymentTransactionId` | `guid?` | |
| `ReceivedAtUtc` | `utc` | |
| `SignatureValid` | `bit` | |
| `PayloadJson` | `json` | Secrets masked before storage (R25) |
| `ProcessingStatus` | `enum` | Received, Processed, Duplicate, Rejected, Deferred (suspended tenant, OPY-7), ManualReview |
| `ProcessingError` | `str(1000)?` | |
| `ProcessedAtUtc` | `utc?` | Updated once by the processor (the only non-append column) |

**E-12:** a webhook arrives before its tenant is known, so this table is platform-level with a nullable `ActivityId`. Only the allowlisted webhook processor reads it (AR-23).

**`finance.OnlineRefund`** **[T][RV]**: `OnlinePaymentTransactionId`, `Amount`, `ProviderRefundId str(100)?` (filtered unique), `Status enum (Requested, Succeeded, Failed)`, `RefundPaymentId guid?` (created only after provider confirmation, OPY-8), `Reason`.

---

## 9. Audit (`audit.AuditLog`) *append-only* (AUD-1..4)

| Column | Type | Notes |
|---|---|---|
| `Id` | `bigint IDENTITY` clustered | **E-13:** insert-heavy, ordered by time |
| `ActivityId` | `guid?` | NULL for platform actions |
| `UserId` | `guid?` | |
| `Actor` | `str(100)` | `user:{id}` or `system:{job}` |
| `Action` | `str(100)` | e.g. `Invoice.Issue`, `Security.IgnoreQueryFilters` |
| `EntityType`, `EntityId` | `str(100)?`, `str(64)?` | |
| `OldValues`, `NewValues` | `json?` | Sensitive fields masked |
| `Reason` | `str(500)?` | |
| `IpAddress`, `UserAgent` | `str(45)?`, `str(400)?` | |
| `CorrelationId` | `str(64)?` | |
| `OccurredAtUtc` | `utc` | |

Index `(ActivityId, OccurredAtUtc DESC)`, `(ActivityId, EntityType, EntityId)`. App login: `DENY UPDATE, DELETE` (AUD-1). Not under the global filter (nullable `ActivityId`); read only through `AuditQueryService`, which always filters by the current Activity and is covered by the leak suite (AUD-3).

---

## 10. Operations (`ops`)

| Table | Columns | Keys |
|---|---|---|
| `ops.JobRun` | `Id bigint IDENTITY`, `JobName str(100)`, `StartedAtUtc`, `FinishedAtUtc?`, `Outcome enum (Running, Succeeded, Failed)`, `ItemsProcessed int`, `Error str(max)?` | Index `(JobName, StartedAtUtc DESC)` |
| `ops.OutboxMessage` | `Id guid`, `ActivityId guid?`, `Type str(200)`, `PayloadJson json`, `OccurredAtUtc`, `ProcessedAtUtc?`, `Attempts int`, `NextAttemptAtUtc utc`, `LastError str(max)?` | Index `(ProcessedAtUtc, NextAttemptAtUtc)` filtered `ProcessedAtUtc IS NULL` |
| `ops.IdempotencyRecord` | `ActivityId guid`, `Key str(100)`, `RequestHash binary(32)`, `ResponseStatus int`, `ResponseBody json`, `CreatedAtUtc`, `ExpiresAtUtc` | PK `(ActivityId, Key)` (Phase 10) |
| `ops.DataProtectionKeys` | EF Core standard shape | AR-30 |

---

## 11. Global check list

| Area | Constraint | Rule |
|---|---|---|
| Tenancy | `(ActivityId, Id)` AK on every [T] table; composite FKs between [T] tables | GEN-2 |
| Money | All `money`/`qty` columns `decimal(18,3)`; costs `decimal(18,6)` | D7, E-3 |
| Stock | Movement `Quantity > 0`; `Direction` matches type; no UPDATE/DELETE | STK-3, STK-4 |
| Stock | One balance per `(Warehouse, Product, LocationKey)` | R12 |
| Counts | One open count per warehouse | CNT-4 |
| Invoices | Gapless filtered unique number; `DueDate ≥ InvoiceDate`; `Paid + Credited ≤ Total` | INV-3, INV-11, INV-10 |
| Lines | `ReturnedQuantity ≤ Quantity`; discount ≤ line subtotal; exemption reason when exempt | RET-2, INV-8, TAX-3 |
| Payments | `AllocatedAmount ≤ Amount`; `RefundedAmount ≤ Amount`; one target per allocation | PAY-6, PAY-8 |
| Webhooks | Unique `(Gateway, ProviderEventId)` and `(Gateway, ProviderTransactionId)` | OPY-4 |
| Subscriptions | One non-terminal subscription per Activity | SUB-1 |
| Membership | One Primary Owner per Activity; one active assignment per (member, role) | USR-2 |
| Branches | One main branch per Activity | BRN-1 |
| Purchases | Unique supplier invoice number per supplier | PUR-5 |
| Settings | `PricesIncludeTax` unchangeable once locked (trigger) | TAX-4 |
| Audit | `DENY UPDATE, DELETE` | AUD-1 |

---

## 12. Rules §15 coverage

| §15 item | Where |
|---|---|
| 1 `ActivityMembershipBranch` | 3.5 |
| 2 `DocumentSequence` | 4.5 |
| 3 Customer/Supplier credit | 6.5, 7 |
| 4 Activity settings + warehouse override | 3.4, 4.1 |
| 5 Tax versioning | 4.2, 3.8 |
| 6 Activity/Subscription statuses | 3.3, 3.7 |
| 7 Invoice statuses, Overdue derived | 6.2 |
| 8 `RowVersion` on StockBalance, Invoice, Payment | 5.1, 6.2, 8.2 (and other [RV] tables) |
| 9 `StockMovement` before/after/total cost | 5.2 |
| 10 `SupplierInvoiceNumber`, `Invoice.WarehouseId`, supplier allocation | 7, 6.2, 8.2 |
| 11 Naming (`ActivityMembership`, `BaseUnitId`) | 3.5, 4.4 |
| 12 Nullable `LocationId` key | 5.1 (E-5) |
| 13 `PlatformSetting` | 3.8 |
| 14 `Plan.TrialDays` | 3.7 |
| 15 Tax catalogue | 3.8, 4.2 |
| 16 `StockCountMode` | 3.4 |

---

## 13. Decisions needing approval

| ID | Decision | Impact if rejected |
|---|---|---|
| E-3 | Unit/average cost at 6 dp (refines D7) | Cost drift on repeated receipts (R8) |
| E-4 | Codes unique including inactive rows | Reuse needs filtered indexes per table and reactivation conflict handling |
| E-9 | Units are tenant-owned, seeded | A platform unit list would be shared and not editable per Activity |
| E-10 | `StockValuation` per warehouse beside location balances | Cost stored on location rows, duplicated |
| E-11 | One `FinancialAccount` table for cash and bank | Two tables and two FKs on Payment/Expense/Income |
| E-12 | `PaymentWebhookEvent` platform-level | Webhooks for unknown references could not be stored |
| E-13 | `AuditLog` uses `bigint` identity | Guid keys on the largest table |
