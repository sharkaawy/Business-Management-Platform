# Business Management Platform: Risk Register

**Source:** Project Plan v2.1 §E (task 0.7). Reviewed at every gate (Plan §D.5): re-read the rows for the phase, tick the verifying test, update the status.
**Owner:** A. Sharkawy (single developer) for every row unless reassigned.
**Status values:** Open (fix not built) · Built (fix built, test missing or red) · Verified (test green in CI) · Closed (verified at release).

| ID | Risk | Phase | Fix | Verifying test(s) | Gate | Status |
|---|---|---|---|---|---|---|
| R1 | Tenant leak (missing filter, `IgnoreQueryFilters`, raw SQL) | 1 | Global filter convention, allowlist (AR-23), leak base class | `TenantLeakTests<T>` for every tenant entity; `ArchitectureTests.IgnoreQueryFilters_OnlyInAllowlist` | G1 | Built (filter + allowlist; per-entity leak suite in 1.10) |
| R2 | Cross-tenant FK | 1 | Composite FKs (E-2), Application guard | `CompositeForeignKeyTests.Raw_SQL_insert_referencing_another_tenants_row_is_rejected_by_SQL_Server` | G1 | Built (DB layer; Application guard in 1.6+) |
| R3 | Client-supplied `ActivityId` | 1 | Claims-only tenant (AR-20) | `ArchitectureTests.Commands_HaveNoActivityId` | G1 | Open |
| R4 | Permissions only in UI | 1–2 | `[RequiresPermission]` pipeline, endpoint policies | `AuthorizationMatrixTests` (every endpoint × role); `ArchitectureTests.EveryHandler_DeclaresPermission` | G2 | Open |
| R5 | Stale permission cache | 1 | `PermissionVersion` key (AR-21) | `PermissionCacheTests.RoleChange_AppliesOnNextRequest` (across Web and Api hosts) | G1 | Open |
| R6 | Oversell / negative stock race | 4 | Guarded atomic update + RowVersion | `StockConcurrencyTests.ParallelSalesOfLastUnit_ExactlyOneSucceeds` | G3 | Open |
| R7 | Balance ≠ ledger | 4 | Single writer (D3), reconciliation job | `StockConcurrencyTests.RandomInterleavings_LedgerMatchesBalance`; `ReconciliationTests.ZeroDrift` | G3 | Open |
| R8 | Edited or lost history; cost drift | 4 | Append-only movements (trigger + DENY), 6-dp cost (CN-001) | `StockMovementTests.UpdateOrDelete_Rejected`; `AverageCostGoldenTests` incl. 1,000-receipt drift | G3 | Open |
| R9 | Numbering gaps / contention | 1, 6 | `UPDLOCK` allocation as the last step | `NumberingLoadTests.FiftyConcurrentIssues_GaplessNoDeadlock` | G4 | Open |
| R9b | Count overlap / drift | 4 | Filtered unique index (CNT-4), recompute at approval | `StockCountTests.SecondOpenCount_Rejected`; `StockCountTests.MovementsDuringCount_Recomputed` | G3 | Open |
| R10 | Tax from current price; rounding drift | 1, 6 | `Money`, line snapshots, returns from snapshot | `TaxGoldenFileTests`; `ReturnTests.UsesOriginalSnapshot` | G4 | Open |
| R11 | Exempt/zero mixed; `PricesIncludeTax` changed late | 6 | Separate tax types, lock trigger | `TaxGoldenFileTests.ExemptVsZeroRated`; `SettingsTests.PricesIncludeTax_LockedAfterFirstIssue` | G4 | Open |
| R12 | Soft-delete vs unique index; nullable key | 3 | E-4 standard, `LocationKey` (E-5) | `UniquenessTests.DeactivateThenReuseCode_Rejected`; `StockBalanceTests.NullLocation_Unique` | — | Partly closed: master-data uniqueness tested in Phase 3 (`UniquenessTests`); `StockBalanceTests.NullLocation_Unique` waits for Phase 4.1 |
| R13 | Oman VAT correctness | 6 | Golden files reviewed by an accountant | Written accountant sign-off stored in `docs/signoff/` | Before Beta | Open |
| R14 | Non-idempotent jobs | 2, 8 | Guarded transitions, `sp_getapplock` | `SubscriptionJobTests.RunTwice_NoChange`; `PendingPaymentJobTests.RunTwice_NoChange` | G2, G5 | Open |
| R15 | Downgrade deleting data | 2 | PLN-10 block-only | `DowngradeTests.OverLimit_BlocksCreate_KeepsData` | G2 | Open |
| R16 | Time zones / UTC | 1 | `IClock`, `IActivityCalendar`, banned APIs | Build (BannedApiAnalyzers); `CalendarTests.MonthBoundary_InActivityZone` | G1 | Open |
| R17 | Module disable breaks dependants | 2 | Dependency validation (M-1, M-2) | `ModuleDependencyTests` | G2 | Open |
| R18 | Over-engineered repositories | 1 | D2, no generic repository | Code review at G1 | G1 | Open |
| R19 | Logic in UI; Web ≠ Api | 1 | Thin hosts (AR-6, AR-7) | `ArchitectureTests.Hosts_DoNotUseInfrastructure`; shared handler tests | G1 | Open |
| R20 | N+1, heavy aggregates in lists | 1, 9 | Query services with projections | `QueryCountTests` on every list endpoint | Phase 12 | Open |
| R21 | Arabic/RTL print issues | 6, 11 | Print templates, localization | Visual check of every print template in ar and en (checklist) | Phase 12 | Open |
| R22 | Over-allocation / over-refund | 7, 8 | Row locks + CHECK constraints | `AllocationTests.Concurrent_NeverExceedsAmount`; `RefundTests.NeverExceedsPaid` | — | Open |
| R23 | Trusting the browser redirect | 8 | Webhook-only state changes | `OnlinePaymentTests.Redirect_ChangesNothing` | G5 | Open |
| R24 | Duplicate / forged webhook | 8 | Signature, unique event id | `WebhookMatrixTests` (duplicate, replay, forged, mismatch, unknown, out-of-order) | G5 | Open |
| R25 | Secret leakage | 8 | Data Protection, masking, log redaction | `SecretMaskingTests`; `LogGrepTests.NoSecretInLogs` | G5 | Open |
| R26 | Webhook for suspended tenant | 8 | Store as Deferred (OPY-7) | `WebhookMatrixTests.SuspendedTenant_Deferred` | G5 | Open |
| R27 | Unsafe production migration | 13 | Backup before bundle, restore drill | Staging rehearsal record | v1.0 | Open |
| R28 | Scope creep | all | Scope fence (Plan §D.4), `Backlog.md` | Backlog review at each gate | each gate | Open |
| R29 | Decision churn | all | Change control (Plan §D.3) | Every change has an entry in `Change Notes.md` | each gate | Open |
| R30 | Rules without tests | all | `Rules.csv` | Phase 12 check: no `Unmapped` rows (CFG-3 excepted) | Phase 12 | Open |
