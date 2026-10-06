using Bmp.Domain.Common;
using Bmp.Domain.Inventory;

namespace Bmp.Domain.Tests.Inventory;

/// <summary>STK-12, STK-14, STK-15, R8: weighted-average cost and the exact stock value.</summary>
public sealed class AverageCostCalculatorTests
{
    private static Quantity Q(decimal v) => Quantity.Of(v);

    private static Cost C(decimal v) => Cost.Of(v);

    [Fact]
    public void First_receipt_sets_quantity_value_and_average()
    {
        var result = AverageCostCalculator.ApplyIn(StockValue.Empty, Q(10), C(2.5m));

        result.TotalCost.ShouldBe(Money.Of(25m));
        result.After.Quantity.ShouldBe(Q(10));
        result.After.TotalValue.ShouldBe(Money.Of(25m));
        result.After.AverageCost.ShouldBe(C(2.5m));
        result.After.LastInCost.ShouldBe(C(2.5m));
    }

    [Fact]
    public void A_second_receipt_blends_the_average_as_in_STK_14()
    {
        var first = AverageCostCalculator.ApplyIn(StockValue.Empty, Q(10), C(10m)).After;

        var second = AverageCostCalculator.ApplyIn(first, Q(30), C(20m)).After;

        second.Quantity.ShouldBe(Q(40));
        second.TotalValue.ShouldBe(Money.Of(700m));
        second.AverageCost.ShouldBe(C(17.5m)); // (10×10 + 30×20) ÷ 40
    }

    [Fact]
    public void An_issue_leaves_the_average_alone_and_takes_value_at_that_average()
    {
        var stock = AverageCostCalculator.ApplyIn(StockValue.Empty, Q(40), C(17.5m)).After;

        var issue = AverageCostCalculator.ApplyOut(stock, Q(10));

        issue.UnitCost.ShouldBe(C(17.5m));
        issue.TotalCost.ShouldBe(Money.Of(175m));
        issue.After.Quantity.ShouldBe(Q(30));
        issue.After.TotalValue.ShouldBe(Money.Of(525m));
        issue.After.AverageCost.ShouldBe(C(17.5m));
    }

    [Fact]
    public void Issuing_everything_takes_the_whole_remaining_value_so_no_rounding_dust_is_left()
    {
        // 3 units at 0.333333 each cost 0.999999 -> 1.000; issuing 1 at a time would leave a residue without the rule.
        var stock = AverageCostCalculator.ApplyIn(StockValue.Empty, Q(3), C(0.333333m)).After;
        stock.TotalValue.ShouldBe(Money.Of(1.000m));

        var afterOne = AverageCostCalculator.ApplyOut(stock, Q(1)).After;
        var afterTwo = AverageCostCalculator.ApplyOut(afterOne, Q(1)).After;
        var last = AverageCostCalculator.ApplyOut(afterTwo, Q(1));

        last.After.Quantity.ShouldBe(Quantity.Zero);
        last.After.TotalValue.ShouldBe(Money.Zero);
    }

    [Fact]
    public void Going_negative_values_the_issue_at_the_last_average_and_keeps_that_average()
    {
        var stock = AverageCostCalculator.ApplyIn(StockValue.Empty, Q(5), C(10m)).After;

        var issue = AverageCostCalculator.ApplyOut(stock, Q(8));

        issue.UnitCost.ShouldBe(C(10m)); // STK-12
        issue.After.Quantity.ShouldBe(Q(-3));
        issue.After.TotalValue.ShouldBe(Money.Of(-30m));
        issue.After.AverageCost.ShouldBe(C(10m));
    }

    [Fact]
    public void A_receipt_that_only_covers_the_deficit_changes_nothing_but_the_value()
    {
        var deficit = new StockValue(Q(-3), Money.Of(-30m), C(10m), C(10m));

        var result = AverageCostCalculator.ApplyIn(deficit, Q(2), C(12m)).After;

        result.Quantity.ShouldBe(Q(-1));
        result.TotalValue.ShouldBe(Money.Of(-6m));
        result.AverageCost.ShouldBe(C(10m)); // nothing positive yet
    }

    [Fact]
    public void A_receipt_that_turns_the_balance_positive_averages_over_the_positive_portion_only()
    {
        var deficit = new StockValue(Q(-5), Money.Of(-50m), C(10m), C(10m));

        var result = AverageCostCalculator.ApplyIn(deficit, Q(15), C(12m)).After;

        result.Quantity.ShouldBe(Q(10));
        result.AverageCost.ShouldBe(C(12m)); // STK-12: the 10 units on hand cost 12, not a blend with the deficit
        result.TotalValue.ShouldBe(Money.Of(130m)); // exact: -50 + 15×12; the variance on the 5 issued units stays visible
    }

    [Fact]
    public void A_cost_override_carries_the_original_cost_exactly_for_reversals_and_transfers()
    {
        var stock = AverageCostCalculator.ApplyIn(StockValue.Empty, Q(10), C(8m)).After;
        stock = AverageCostCalculator.ApplyIn(stock, Q(10), C(12m)).After; // average is now 10

        var reversal = AverageCostCalculator.ApplyOut(stock, Q(10), C(12m));

        reversal.UnitCost.ShouldBe(C(12m));
        reversal.TotalCost.ShouldBe(Money.Of(120m));
        reversal.After.TotalValue.ShouldBe(Money.Of(80m));
    }

    [Fact]
    public void A_movement_quantity_is_always_positive()
    {
        Should.Throw<DomainException>(() => AverageCostCalculator.ApplyIn(StockValue.Empty, Quantity.Zero, C(1m)));
        Should.Throw<DomainException>(() => AverageCostCalculator.ApplyOut(StockValue.Empty, Q(-1)));
    }

    [Fact]
    public void A_thousand_receipts_and_issues_keep_the_value_equal_to_the_sum_of_movement_costs()
    {
        // Change note "StockValuation.TotalValue": the old recompute-from-previous-average drifted 0.028 OMR here.
        var random = new Random(20261006);
        var stock = StockValue.Empty;
        var sum = Money.Zero;

        for (var i = 0; i < 1_000; i++)
        {
            var receive = stock.Quantity <= Quantity.Zero || random.Next(3) > 0;
            if (receive)
            {
                var step = AverageCostCalculator.ApplyIn(stock, Q(random.Next(1, 50)), C(random.Next(1, 90_000) / 1000m));
                sum += step.TotalCost;
                stock = step.After;
            }
            else
            {
                var quantity = Q(random.Next(1, Math.Max(2, (int)stock.Quantity.Value)));
                var step = AverageCostCalculator.ApplyOut(stock, quantity);
                sum -= step.TotalCost;
                stock = step.After;
            }

            stock.TotalValue.ShouldBe(sum); // exact at every step, not just at the end
        }
    }
}
