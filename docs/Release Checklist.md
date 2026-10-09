# Release checklist

Items that cannot be closed in code. Each one is owned by a person and checked off before the release it names.

| # | Item | Needed before | Owner | Status |
|---|---|---|---|---|
| RC-1 | Run `deploy/stock-ledger-permissions.sql` on every environment with the application's database user (second guard for STK-3; the trigger is the first) | First deploy (Phase 13) | DBA / developer | Open |
| RC-2 | Accountant signs off the golden files and the review sheet from task 6.7 | Beta (after Phase 9) | Accountant | Open |
| RC-3 | Rehearse restore from backup before the first migration bundle runs in production (R27) | v1.0 (Phase 13) | Developer | Open |
| RC-4 | Run `deploy/ledger-permissions-finance.sql` on every environment with the application's database user (second guard for the cash book and payment allocations; the triggers are the first) | First deploy (Phase 13) | DBA / developer | Open |
| RC-5 | Owner approves CN-006 (payments, refunds, voids, expenses, income, invoice status) | Gate G5 | Owner | Open |

## Design notes carried into later phases

- **Branch scope (BRN-4)** is a query filter on branch-scoped documents and stock movements, and on balances and valuations through their warehouse.
  Document *lines* have no branch of their own and are read through their header; a new report must start from the header or the warehouse, not from a line table.
- **Document numbers** for adjustments, counts, transfers, orders and returns come from an Activity-wide sequence, because `Number` is unique per Activity.
  Invoices and credit notes number per branch and series (BRN-7, NUM-2).
