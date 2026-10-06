using Bmp.Domain.Common;
using Bmp.Domain.Platform;

namespace Bmp.Domain.Taxation;

/// <summary>One line after tax (TAX-5). <see cref="Net"/> excludes tax; <see cref="Total"/> is what the line costs.</summary>
public readonly record struct TaxedLine(TaxType TaxType, decimal Rate, Money Net, Money Tax, Money Total);

/// <summary>Document totals, with the three tax types kept apart for the tax reports (TAX-2, TAX-10).</summary>
public readonly record struct TaxTotals(Money Subtotal, Money TaxableTotal, Money ZeroRatedTotal, Money ExemptTotal, Money TaxTotal, Money Total);

/// <summary>
/// The one place tax is calculated (R10, R11): pure functions, no I/O. Tax is worked out per line and rounded once, half
/// away from zero (TAX-5, GEN-4); a document's tax is the sum of its lines, never a percentage of its total. Exempt
/// (no tax, not creditable) and zero-rated (taxable at 0%) are different types and stay different in the totals (TAX-2).
/// </summary>
public static class TaxCalculator
{
    /// <summary>Quantity × unit price − discount, rounded once. The discount may not exceed the line subtotal (INV-8).</summary>
    public static Result<Money> LineAmount(Quantity quantity, Cost unitPrice, Money discount)
    {
        if (!quantity.IsPositive)
        {
            return Error.Validation("INV-2", "Errors.Validation", new Dictionary<string, string[]> { ["Quantity"] = ["Errors.Tax.QuantityPositive"] });
        }

        var subtotal = unitPrice.Total(quantity);
        if (discount.IsNegative || discount > subtotal)
        {
            return Error.Validation("INV-8", "Errors.Validation", new Dictionary<string, string[]> { ["Discount"] = ["Errors.Tax.DiscountExceedsLine"] });
        }

        return subtotal - discount;
    }

    /// <param name="lineAmount">The line after discount. Tax-exclusive, or tax-included when <paramref name="pricesIncludeTax"/> (TAX-4).</param>
    public static Result<TaxedLine> Calculate(Money lineAmount, TaxType taxType, decimal rate, bool pricesIncludeTax)
    {
        if (lineAmount.IsNegative)
        {
            return Error.Validation("TAX-5", "Errors.Validation", new Dictionary<string, string[]> { ["Amount"] = ["Errors.Tax.AmountNegative"] });
        }

        if (taxType != TaxType.Standard)
        {
            // Zero-rated and exempt lines carry no tax whichever way prices are entered (TAX-2).
            return rate == 0m
                ? new TaxedLine(taxType, 0m, lineAmount, Money.Zero, lineAmount)
                : Error.Validation("TAX-2", "Errors.Validation", new Dictionary<string, string[]> { ["Rate"] = ["Errors.Taxes.ZeroForExemptAndZeroRated"] });
        }

        if (rate is < 0m or > 100m)
        {
            return Error.Validation("TAX-1", "Errors.Validation", new Dictionary<string, string[]> { ["Rate"] = ["Errors.Taxes.RateRange"] });
        }

        if (pricesIncludeTax)
        {
            var tax = lineAmount.Multiply(rate / (100m + rate)); // the tax inside a tax-inclusive amount
            return new TaxedLine(taxType, rate, lineAmount - tax, tax, lineAmount);
        }

        var added = lineAmount.Percent(rate);
        return new TaxedLine(taxType, rate, lineAmount, added, lineAmount + added);
    }

    /// <summary>TAX-5: the document's tax is the sum of the line taxes. Net amounts are grouped by tax type.</summary>
    public static TaxTotals Summarize(IEnumerable<TaxedLine> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var all = lines.ToList();

        Money Sum(Func<TaxedLine, Money> pick, Func<TaxedLine, bool>? where = null) => Money.Sum(all.Where(where ?? (_ => true)).Select(pick));

        return new TaxTotals(
            Subtotal: Sum(l => l.Net),
            TaxableTotal: Sum(l => l.Net, l => l.TaxType == TaxType.Standard),
            ZeroRatedTotal: Sum(l => l.Net, l => l.TaxType == TaxType.ZeroRated),
            ExemptTotal: Sum(l => l.Net, l => l.TaxType == TaxType.Exempt),
            TaxTotal: Sum(l => l.Tax),
            Total: Sum(l => l.Total));
    }
}
