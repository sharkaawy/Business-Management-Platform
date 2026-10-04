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

## Approvals recorded without a change note

These were decided while documents were still drafts, before freezing, so no change note is needed. They are listed for traceability.

| Date | Item | Document |
|---|---|---|
| 2026-10-04 | Business Rules §14 defaults confirmed; configurable values moved to settings (§16, CFG-1..6) | Business Rules v1.0 final |
| 2026-10-04 | ERD decisions E-3..E-13 approved | ERD v2.0 |
| 2026-10-04 | Architecture v1.0, Modules v1.0, Permissions v1.0 approved; O-1 (no storekeeper receipt in v1, backlog B-7) and M-4 (no stock back-fill on re-enabling Inventory) accepted | Architecture, Modules, Permissions |
