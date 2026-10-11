# Business Management Platform: Risk Register

**Source:** Project Plan v2.1 §E (task 0.7). Reviewed at every gate (Plan §D.5): re-read the rows for the phase, tick the verifying test, update the status.
**Owner:** A. Sharkawy (single developer) for every row unless reassigned.
**Status values:** Open (fix not built) · Built (fix built, test missing or red) · Verified (test green in CI) · Closed (verified at release).

| ID | Risk | Phase | Fix | Verifying test(s) | Gate | Status |
|---|---|---|---|---|---|---|
| R1 | Tenant leak (missing filter, `IgnoreQueryFilters`, raw SQL) | 1 | Global filter convention, allowlist (AR-23), leak base class | `TenantLeakTests<T>` for every tenant entity; `ArchitectureTests.IgnoreQueryFilters_OnlyInAllowlist` | G1 | Built (filter + allowlist; per-entity leak suite in 1.10) |
| R2 | Cross-tenant FK | 1 | Composite FKs (E-2), Application guard | `CompositeForeignKeyTests.Raw_SQL_insert_referencing_another_tenants_row_is_rejected_by_SQL_Server` | G1 | Built (DB layer; Application guard in 1.6+) |
| R3 | Client-supplied `ActivityId` | 1 | Claims-only tenant (AR-20) | `ArchitectureTests.Commands_HaveNoActivityId` | G1 | Open |
| R4 | Permissions only in UI | 1–2 | `[RequiresPermission]` pipeline, endpoint policies | `AuthorizationMatrixTests` (every endpoint × role); `ArchitectureTests.EveryHandler_DeclaresPermission` | G2 | Built (handler matrix and API endpoint matrix green locally) |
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
| R20 | N+1, heavy aggregates in lists | 1, 9 | Query services with projections | `ReportTests.Every_report_runs_a_fixed_number_of_queries_however_many_documents_there_are` (tax report, dashboard, ageing, cash book); `QueryCountTests` on every list endpoint in Phase 12 | Phase 12 | Verified (reports and every list handler have fixed query counts) |
| R21 | Arabic/RTL print issues | 6, 11 | Print templates, localization | Visual check of every print template in ar and en (checklist) | Phase 12 | Partly built (localization tests green; visual check of print templates open) |
| R22 | Over-allocation / over-refund | 7, 8 | Row versions on payment and invoice + CHECK constraints | `PaymentTests.Parallel_allocations_of_the_same_payment_cannot_pass_its_amount`, `Parallel_payments_against_one_invoice_cannot_pay_it_twice`, `The_database_itself_refuses_over_allocation_and_over_payment_whatever_wrote_it`, `A_refund_past_the_unallocated_part_reverses_allocations_and_the_invoice_owes_again` | G5 | Verified (green locally) |
| R23 | Trusting the browser redirect | 8 | Webhook-only state changes; the return page reads our own record | `OnlinePaymentTests.Initiating_creates_a_pending_transaction_and_sends_the_provider_the_amount_in_baisa` (the return page changes nothing) | G5 | Verified (green locally) |
| R24 | Duplicate / forged webhook | 8 | Signature checked before the event id is claimed; unique `(GatewayId, ProviderEventId)` | `OnlinePaymentTests` (valid, duplicate, simultaneous duplicate, different events for one payment, forged, tampered, replayed, unsigned, amount and currency mismatch, unknown reference, other Activity secret, out-of-order); `ThawaniProviderTests` | G5 | Verified (green locally) |
| R25 | Secret leakage | 8 | Data Protection, write-only secrets, masked payloads, no body logging | `OnlinePaymentTests.Gateway_secrets_are_write_only_encrypted_and_never_shown_or_audited`, `No_secret_reaches_a_stored_payload_an_audit_value_or_a_log_line` (searches every captured log line) | G5 | Verified (green locally) |
| R26 | Webhook for suspended tenant | 8 | Store as Deferred (OPY-7), applied when active again, manual review after 7 days | `OnlinePaymentTests.A_webhook_for_a_suspended_Activity_is_stored_and_applied_when_it_is_active_again` | G5 | Verified (green locally) |
| R27 | Unsafe production migration | 13 | Backup before bundle, restore drill | Staging rehearsal record | v1.0 | Built (deploy script with mandatory verified backup, rollback script and runbook, tests of the order); rehearsal on Staging open (RC-16) |
| R28 | Scope creep | all | Scope fence (Plan §D.4), `Backlog.md` | Backlog review at each gate | each gate | Open |
| R29 | Decision churn | all | Change control (Plan §D.3) | Every change has an entry in `Change Notes.md` | each gate | Open |
| R30 | Rules without tests | all | `Rules.csv` | Phase 12 check: no `Unmapped` rows (CFG-3 excepted) | Phase 12 | Verified (`TraceabilityTests`; 168 covered, 2 not applicable, 2 deferred with backlog items) |
