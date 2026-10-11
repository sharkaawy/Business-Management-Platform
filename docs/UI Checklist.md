# UI checklist (per screen)

Plan phase 11, risks R19 and R21. A screen is done when every line below is true for it. The first block is checked by tests or by the build; the second block is a person looking at the screen, in Arabic **and** in English.

## Checked by the build and the tests

| # | Check | How |
|---|---|---|
| 1 | The page holds no business logic: it calls a handler and shows the result | `LayerTests` (hosts reference Infrastructure only from `Program`) and the handler tests |
| 2 | Every message a handler can return has an English and an Arabic text | `LocalizationTests.Every_error_key_has_an_English_and_an_Arabic_text` |
| 3 | The two resource files have the same keys, no empty text, and the same `{0}` placeholders | `LocalizationTests` |
| 4 | The language comes from the cookie, then the member, then the browser, then Arabic | `LocalizationTests.The_language_comes_from_the_cookie_...` |
| 5 | The page compiles with every text going through the localizer | the Razor build |
| 6 | The server enforces the permission the page only hides a button for | the handler pipeline and the permission matrix tests |

## Checked by looking (each screen, in `ar` and in `en`)

| # | Check |
|---|---|
| 7 | Direction: the sidebar, tables, forms and breadcrumb mirror; numbers and codes stay left-to-right and readable |
| 8 | Nothing is cut off or overlapping in Arabic (Arabic text is often longer on buttons and headings) |
| 9 | Validation: a wrong or missing field shows the message next to the field and a summary; the message is in the screen language |
| 10 | A failed action keeps what the person typed and says why in the screen language |
| 11 | Empty state: a list with no rows says what to do next |
| 12 | Buttons the member may not press are not shown; pressing the URL directly gives "access denied", not data |
| 13 | A destructive button asks first and the question is in the screen language |
| 14 | Keyboard: every control can be reached with Tab in a sensible order; the focus ring is visible; "Skip to content" works |
| 15 | Every input has a label (not only a placeholder); every icon-only button has an accessible name |
| 16 | Messages that appear after an action are announced (`role="status"` for success, `role="alert"` for failure) |
| 17 | Contrast is readable in light and dark themes |
| 18 | Phone width: the table scrolls inside its frame and the form is usable |

## Print templates (R21)

There are two print layouts today: the sales invoice (`/Sales/Invoices/Print`, Arabic or English with its own switch, and Western or Arabic-Indic digits) and the tax report page (print stylesheet). Other documents (credit note, receipt, purchase order, count sheet) get a layout when they are asked for; add each to this list then. For each: print preview (or Save as PDF) **in Arabic and in English**, and check

- right-to-left layout in Arabic, with the table columns in reading order;
- the Arabic font renders without broken letters, and mixed Arabic and Latin text (names with numbers) keeps its order;
- amounts are right-aligned with three decimals and the currency code;
- dates are `yyyy-MM-dd` (never day/month order, which an English reader takes the other way);
- the page breaks do not split a line or the totals from their table;
- the footer text of the Activity (Arabic or English) is the one that matches the document language.

Record the result of each check in the release checklist item RC-13 (who, when, which browser).
