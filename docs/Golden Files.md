# Golden files: sales and tax figures for accountant review (R13, gate G4)

**File:** `tests/Bmp.Domain.Tests/Golden/sales-invoices.json`. Checked by `GoldenFileTests` on every build.

The expected figures were worked out **by hand from the rules**, then compared with what the code produces. They match. The accountant's job is to confirm the **rules and the figures are right for Oman VAT practice**, not to read code. Sign off by filling `signedOff.by` and `signedOff.on` in the JSON.

## Conventions the figures rely on

| # | Convention | Rule |
|---|---|---|
| 1 | All amounts have 3 decimals; every rounding is half away from zero. | GEN-4 |
| 2 | Tax is rounded **per line** and the invoice tax is the sum of the line taxes, never a percentage of the total. | TAX-5 |
| 3 | Tax-exclusive prices: `tax = round(line × rate)`; `total = line + tax`. | TAX-4 |
| 4 | Tax-inclusive prices: `tax = round(line × rate ÷ (100 + rate))`; `net = line − tax`. | TAX-4 |
| 5 | Zero-rated and exempt lines carry no tax, but stay in **separate** totals (zero-rated is taxable at 0%, exempt is outside VAT). | TAX-2 |
| 6 | A return takes the original line's net and tax **in proportion** to the quantity; the **last** unit takes what is left, so the returns add up exactly to the line. | TAX-9, RET-2 |
| 7 | A price adjustment (credit note without goods) takes the original line's rate, worked out the way the invoice entered prices. | RET-4 |

## Invoices (rate 5% unless stated)

| Case | Prices | Lines | Net | Tax | Total |
|---|---|---|---|---|---|
| S1 | exclusive | 3 × 10.000 | 30.000 | 1.500 | 31.500 |
| S2 | exclusive | 3 × 10.000 − 2.000 discount | 28.000 | 1.400 | 29.400 |
| S3 | inclusive | 1 × 105.000 | 100.000 | 5.000 | 105.000 |
| S4 | inclusive | 1 × 10.000 | 9.524 | 0.476 | 10.000 |
| S5 | exclusive | 3 lines of 1 × 0.333 | 0.999 | 0.051 (3 × 0.017) | 1.050 |
| S6 | exclusive | 2 × 12.500 standard; 1 × 40.000 zero-rated; 4 × 2.250 exempt | 74.000 (25.000 taxable, 40.000 zero-rated, 9.000 exempt) | 1.250 | 75.250 |
| S7 | exclusive, rate 7.5% | 1 × 19.990 | 19.990 | 1.499 | 21.489 |
| S8 | exclusive | 2.500 × 4.200 | 10.500 | 0.525 | 11.025 |
| S9 | inclusive | 3 × 10.000 | 28.571 | 1.429 | 30.000 |

S5 shows the per-line rule: computed on the total, the tax would be 0.050 and the total 1.049.

## Returns (shares of the original line)

| Case | Returns, one unit at a time | Net | Tax |
|---|---|---|---|
| S2 (3 units) | 1st / 2nd / 3rd | 9.333 / 9.333 / 9.334 | 0.467 / 0.467 / 0.466 |
| S9 (3 units, inclusive) | 1st / 2nd / 3rd | 9.524 / 9.524 / 9.523 | 0.476 / 0.476 / 0.477 |

Each row sums exactly to the original line (S2: 28.000 and 1.400; S9: 28.571 and 1.429).

## Credit notes without goods

| Case | Prices | Amount entered | Net | Tax | Total |
|---|---|---|---|---|---|
| C1 | exclusive, 5% | 6.000 | 6.000 | 0.300 | 6.300 |
| C2 | inclusive, 5% | 21.000 | 20.000 | 1.000 | 21.000 |
| C3 | exclusive, zero-rated | 8.000 | 8.000 | 0 | 8.000 |

## Questions for the accountant

1. **"Subtotal" on a tax-inclusive invoice.** The invoice's *Subtotal* is the quantity × price **as entered, before discount**. On a tax-inclusive invoice that figure already contains tax (S3: Subtotal 105.000, Taxable 100.000, Tax 5.000, Total 105.000). Should the printed Subtotal instead show the net?
2. **Rounding of an inclusive line** (S4): tax is rounded first and net is the remainder. The other order (net rounded, tax the remainder) gives 9.524 / 0.476 here but can differ by 0.001 on other amounts. Which order does the tax authority expect?
3. **Return shares** (S2, S9): the last unit takes the remainder. Is a 0.001 difference between units acceptable on a credit note?
4. **Customer credit** (not in this file): credit from a return on a paid invoice is held as customer credit and is never paid out automatically.

Sign-off: ______________________  Date: ____________
