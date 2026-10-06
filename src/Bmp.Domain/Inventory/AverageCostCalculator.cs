using Bmp.Domain.Common;

namespace Bmp.Domain.Inventory;

/// <summary>
/// The valuation of one product in one warehouse (ERD §5.1, E-10). <see cref="TotalValue"/> is the source of truth:
/// it always equals Σ In-movement costs minus Σ Out-movement costs, to the fils.
/// </summary>
public readonly record struct StockValue(Quantity Quantity, Money TotalValue, Cost AverageCost, Cost? LastInCost)
{
    public static StockValue Empty => new(Quantity.Zero, Money.Zero, Cost.Zero, null);
}

/// <summary>The outcome of one movement: the cost it carries and the valuation after it.</summary>
public readonly record struct CostOutcome(StockValue After, Cost UnitCost, Money TotalCost);

/// <summary>
/// Weighted-average cost (STK-14, STK-15, STK-12; change note "StockValuation.TotalValue"). Pure arithmetic with no
/// I/O, so the posting service and the tests share it. The average is recomputed from the stored total value, never from
/// the previous average, so rounding cannot accumulate.
/// </summary>
public static class AverageCostCalculator
{
    /// <summary>
    /// Stock In. Average = (value + in-cost) ÷ new quantity (STK-14). When the balance was negative and turns positive
    /// the average restarts at this receipt's cost, because only the positive portion carries it (STK-12); the value
    /// stays exact, so any difference to the cost already issued remains visible in <see cref="StockValue.TotalValue"/>.
    /// </summary>
    public static CostOutcome ApplyIn(StockValue before, Quantity quantity, Cost unitCost)
    {
        RequirePositive(quantity);

        var totalCost = unitCost.Total(quantity);
        var newQuantity = before.Quantity + quantity;
        var newValue = before.TotalValue + totalCost;

        Cost average;
        if (newQuantity <= Quantity.Zero)
        {
            average = before.AverageCost; // still empty or in deficit: nothing positive to average over
        }
        else if (before.Quantity < Quantity.Zero)
        {
            average = unitCost;
        }
        else
        {
            average = newValue.IsNegative ? Cost.Zero : Cost.PerUnit(newValue, newQuantity);
        }

        return new CostOutcome(new StockValue(newQuantity, newValue, average, unitCost), unitCost, totalCost);
    }

    /// <summary>
    /// Stock Out at the current average (STK-8), which an Out never changes (STK-14). Emptying the stock takes the
    /// whole remaining value, so nothing is left behind by rounding. <paramref name="unitCostOverride"/> is for
    /// reversals and transfers, which must carry the original cost exactly (STK-3, STK-15).
    /// </summary>
    public static CostOutcome ApplyOut(StockValue before, Quantity quantity, Cost? unitCostOverride = null)
    {
        RequirePositive(quantity);

        var unitCost = unitCostOverride ?? before.AverageCost;
        var totalCost = unitCost.Total(quantity);
        var newQuantity = before.Quantity - quantity;

        if (unitCostOverride is null && before.Quantity > Quantity.Zero && newQuantity == Quantity.Zero && before.TotalValue > Money.Zero)
        {
            totalCost = before.TotalValue;
        }

        return new CostOutcome(
            new StockValue(newQuantity, before.TotalValue - totalCost, before.AverageCost, before.LastInCost),
            unitCost,
            totalCost);
    }

    private static void RequirePositive(Quantity quantity)
    {
        if (!quantity.IsPositive)
        {
            throw new DomainException($"A stock movement quantity is always positive (STK-4), got {quantity}.");
        }
    }
}
