using Bmp.Domain.Common;
using Bmp.Domain.Platform;
using Bmp.Domain.Taxation;

namespace Bmp.Domain.Tests.Taxation;

/// <summary>TAX-2, TAX-4, TAX-5, GEN-4, INV-8, R10, R11. Expected figures are worked by hand in the comments.</summary>
public sealed class TaxCalculatorTests
{
    private static Money M(decimal v) => Money.Of(v);

    private static TaxedLine Line(decimal amount, TaxType type, decimal rate, bool inclusive) =>
        TaxCalculator.Calculate(M(amount), type, rate, inclusive).Value;

    [Fact]
    public void Exclusive_prices_add_the_tax_on_top()
    {
        var line = Line(100m, TaxType.Standard, 5m, inclusive: false);

        (line.Net, line.Tax, line.Total).ShouldBe((M(100m), M(5m), M(105m)));
    }

    [Fact]
    public void Inclusive_prices_take_the_tax_out_of_the_amount()
    {
        var line = Line(105m, TaxType.Standard, 5m, inclusive: true);

        (line.Net, line.Tax, line.Total).ShouldBe((M(100m), M(5m), M(105m)));
    }

    [Fact]
    public void Tax_rounds_half_away_from_zero_once_per_line()
    {
        // 10.333 x 5% = 0.51665 -> 0.517
        Line(10.333m, TaxType.Standard, 5m, inclusive: false).Tax.ShouldBe(M(0.517m));
        // 1.000 inclusive at 5%: 1 x 5/105 = 0.047619 -> 0.048, net 0.952
        var inclusive = Line(1m, TaxType.Standard, 5m, inclusive: true);
        (inclusive.Tax, inclusive.Net).ShouldBe((M(0.048m), M(0.952m)));
    }

    [Fact]
    public void A_document_sums_line_taxes_instead_of_taxing_its_total()
    {
        // Three lines of 0.333 at 5%: each tax is 0.01665 -> 0.017, so 0.051. Taxing the 0.999 total would give 0.04995 -> 0.050.
        var lines = Enumerable.Range(0, 3).Select(_ => Line(0.333m, TaxType.Standard, 5m, inclusive: false)).ToList();

        var totals = TaxCalculator.Summarize(lines);

        totals.TaxTotal.ShouldBe(M(0.051m));
        totals.Subtotal.ShouldBe(M(0.999m));
        totals.Total.ShouldBe(M(1.050m));
    }

    [Theory]
    [InlineData(TaxType.ZeroRated)]
    [InlineData(TaxType.Exempt)]
    public void Zero_rated_and_exempt_lines_never_carry_tax_whichever_way_prices_are_entered(TaxType type)
    {
        foreach (var inclusive in new[] { false, true })
        {
            var line = Line(80m, type, 0m, inclusive);
            (line.Net, line.Tax, line.Total).ShouldBe((M(80m), Money.Zero, M(80m)));
        }
    }

    [Fact]
    public void Exempt_and_zero_rated_are_reported_apart_from_each_other_and_from_taxable()
    {
        var totals = TaxCalculator.Summarize(
        [
            Line(100m, TaxType.Standard, 5m, inclusive: false),
            Line(40m, TaxType.ZeroRated, 0m, inclusive: false),
            Line(25m, TaxType.Exempt, 0m, inclusive: false),
        ]);

        (totals.TaxableTotal, totals.ZeroRatedTotal, totals.ExemptTotal).ShouldBe((M(100m), M(40m), M(25m)));
        (totals.TaxTotal, totals.Subtotal, totals.Total).ShouldBe((M(5m), M(165m), M(170m)));
    }

    [Fact]
    public void Inclusive_and_exclusive_documents_agree_when_given_equivalent_amounts()
    {
        var exclusive = TaxCalculator.Summarize([Line(200m, TaxType.Standard, 5m, inclusive: false)]);
        var inclusive = TaxCalculator.Summarize([Line(210m, TaxType.Standard, 5m, inclusive: true)]);

        inclusive.ShouldBe(exclusive);
    }

    [Fact]
    public void Rates_and_amounts_are_validated()
    {
        TaxCalculator.Calculate(M(10m), TaxType.Standard, -1m, false).Error!.Code.ShouldBe("TAX-1");
        TaxCalculator.Calculate(M(10m), TaxType.Standard, 100.0001m, false).Error!.Code.ShouldBe("TAX-1");
        TaxCalculator.Calculate(M(10m), TaxType.ZeroRated, 5m, false).Error!.Code.ShouldBe("TAX-2");
        TaxCalculator.Calculate(M(10m), TaxType.Exempt, 5m, true).Error!.Code.ShouldBe("TAX-2");
        TaxCalculator.Calculate(M(-1m), TaxType.Standard, 5m, false).Error!.Type.ShouldBe(ErrorType.Validation);
    }

    [Fact]
    public void A_line_amount_is_quantity_times_price_less_discount_rounded_once()
    {
        // 3 x 0.333333 = 0.999999 -> 1.000; less 0.250
        TaxCalculator.LineAmount(Quantity.Of(3m), Cost.Of(0.333333m), M(0.250m)).Value.ShouldBe(M(0.750m));
    }

    [Fact]
    public void A_discount_cannot_exceed_the_line_and_the_quantity_must_be_positive()
    {
        TaxCalculator.LineAmount(Quantity.Of(2m), Cost.Of(5m), M(10.001m)).Error!.Code.ShouldBe("INV-8");
        TaxCalculator.LineAmount(Quantity.Of(2m), Cost.Of(5m), M(10m)).Value.ShouldBe(Money.Zero); // a fully discounted line is allowed
        TaxCalculator.LineAmount(Quantity.Of(2m), Cost.Of(5m), M(-1m)).Error!.Code.ShouldBe("INV-8");
        TaxCalculator.LineAmount(Quantity.Zero, Cost.Of(5m), Money.Zero).Error!.Code.ShouldBe("INV-2");
    }

    [Fact]
    public void Oman_VAT_example_matches_a_hand_calculation()
    {
        // 12 pieces at 3.450, discount 4.140, 5% VAT: line 37.260, tax 1.863, total 39.123
        var amount = TaxCalculator.LineAmount(Quantity.Of(12m), Cost.Of(3.45m), M(4.14m)).Value;
        var line = TaxCalculator.Calculate(amount, TaxType.Standard, 5m, false).Value;

        (amount, line.Tax, line.Total).ShouldBe((M(37.260m), M(1.863m), M(39.123m)));
    }
}
