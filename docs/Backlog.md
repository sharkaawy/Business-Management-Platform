# Backlog (outside v1 scope)

Scope fence per Project Plan §D.4. New ideas land here, not in the current phase. Reviewed at each gate.

| # | Item | Source | Added |
|---|---|---|---|
| B-1 | POS hardware (printers, drawers, scanners beyond keyboard wedge) | Plan §D.4 | 2026-10-04 |
| B-2 | Multi-currency | INV-12 | 2026-10-04 |
| B-3 | FIFO and Standard costing | STK-16 | 2026-10-04 |
| B-4 | In-transit transfers (Shipped → Received) | TRF-3 | 2026-10-04 |
| B-5 | MAUI offline sync | D6 | 2026-10-04 |
| B-6 | Accounting ledger and period closing | PAY-9 | 2026-10-04 |
| B-7 | Goods Receipt document (quantities only) for storekeepers | Permissions O-1 | 2026-10-04 |
| B-8 | Price lists (`ProductPrice.PriceListId`) | ERD §4.4 | 2026-10-04 |
| B-9 | Debit note as its own document | ERD §6.4 | 2026-10-04 |
| B-10 | Customer and supplier credit view that includes unallocated payments (today they stay on the payment, CN-006 item 1) | CN-006 | 2026-10-09 |
| B-11 | Refund of customer credit as an outgoing payment (`CustomerCreditEntryType.Refunded`) | RET-5 | 2026-10-09 |
| B-12 | Historical "as of" ageing report and ageing by invoice | Plan 7.6 | 2026-10-09 |
| B-13 | Payment states for purchase invoices (PartiallyPaid, Paid), if the owner wants them stored | CN-006 item 4 | 2026-10-09 |
| B-14 | Provider refund webhook (a refund the provider only accepts stays `Requested` today) | CN-007 item 6 | 2026-10-09 |
| B-15 | Rate limiting and an IP allowlist in front of `/webhooks/{gateway}` | CN-007 item 8 | 2026-10-09 |
| B-16 | Tax report on a cash basis (by payment date) if the tax authority asks for it | CN-008 item 2 | 2026-10-09 |
| B-17 | Move the tax report grouping into SQL for very large periods | CN-008 item 3 | 2026-10-09 |
| B-18 | Sales, purchase and inventory report pages (the permissions exist) | CN-008 item 6 | 2026-10-09 |
| B-19 | ~~Page the list queries in SQL~~ **Done 2026-11-13 for 15 lists (CN-016).** Still open: B-37 | CN-009 item 7 | 2026-10-09 |
| B-20 | Move the response shapes of the API into `Bmp.Contracts` when the MAUI app starts | CN-009 item 8 | 2026-10-09 |
| B-21 | ~~API endpoints for the rest of the handlers~~ **Done 2026-11-13 (CN-014): 119 endpoints for stock, purchasing, returns, credit notes, payments, online payments, expenses, income, reference data, reports, and products, categories and units.** Left out on purpose: the rest of the administration and configuration (CN-014 item 3) | CN-009 item 8 | 2026-10-09 |
| B-22 | Recover an idempotency key left "in progress" by a crash sooner than the 24 hour cleanup | CN-009 item 6 | 2026-10-09 |
| B-23 | Arabic-Indic digits as a display option per member | CN-010 item 4 | 2026-10-09 |
| B-24 | Translate data-driven names (module, role and permission display names, plan names) | CN-010 item 6 | 2026-10-09 |
| B-25 | Save the language button's choice on the member (`PreferredCulture`) so it follows them to another device | CN-010 item 2 | 2026-10-09 |
| B-26 | Blazor for the POS, invoice editor and stock count (plan 11) once the MAUI/API shape is settled; the Razor pages stay until then | Plan 11 | 2026-10-09 |
| B-27 | Mirror direction arrows (back and next) in Arabic | CN-010 item 7 | 2026-10-09 |
| B-28 | Translate status words (Draft, Posted, Paid, ...) shown from enums; the status pills in `site.js` match the English word today, so they need a code attribute first | CN-010 item 6 | 2026-10-09 |
| B-29 | Platform settings table (`PlatformSetting`, CFG-1): grace days, trial length and the like are constants in code today; move them to settings with min/max validation when the Platform Admin needs to change them | CFG-1 | 2026-10-11 |
| B-30 | ~~Tax exemption reason on document lines (TAX-3)~~ **Done 2026-11-13 for sales invoices (CN-013).** Still open: purchase invoices and credit-note lines do not carry a reason (CN-013 item 5) | TAX-3 | 2026-10-11 |
| B-31 | Per-address rate limit on the Web sign-in page (the Api has one; lockout covers the Web today) | Security Review | 2026-10-11 |
| B-32 | Build-server step for `dotnet list package --vulnerable` and automatic dependency updates | Security Review | 2026-10-11 |
| B-33 | Platform Admin pages show dates as `d MMM yyyy` with English month names in Arabic; use the ISO format or Arabic month names | RC-13 check | 2026-10-11 |
| B-34 | Role names from the database (Owner, Cashier...) show in English in the Activities list in Arabic; map system role keys to the `Roles.*` texts (same family as B-24) | RC-13 check | 2026-10-11 |
| B-35 | ~~Per-business allowlist of return addresses for online payments~~ **Done 2026-11-13 (CN-015).** | CN-014 item 5 | 2026-11-13 |
| B-36 | Report export (`ExportReportQuery`, Excel file) and attachment upload and download through the API (files, not JSON) | CN-014 item 3 | 2026-11-13 |
| B-37 | Page the stock on-hand list in SQL (it groups balances by warehouse and product in memory), and use the SQL paging in the web list pages (they still read whole lists) | CN-016 item 3 | 2026-11-13 |
