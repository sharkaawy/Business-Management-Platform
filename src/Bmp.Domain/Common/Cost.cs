using System.Globalization;

namespace Bmp.Domain.Common;

/// <summary>
/// A unit cost or average cost at 6 decimals (CN-001, E-3). Kept precise so the weighted average does
/// not drift (STK-14, R8); it becomes <see cref="Money"/> only when multiplied into a total.
/// </summary>
public readonly record struct Cost : IComparable<Cost>
{
    public const int Scale = 6;

    private Cost(decimal value) => Value = value;

    public decimal Value { get; }

    public static Cost Zero => default;

    /// <summary>Rounds to 6 decimals, half away from zero. Costs are never negative (STK-7).</summary>
    public static Cost Of(decimal value)
    {
        if (value < 0m)
        {
            throw new DomainException($"Cost cannot be negative ({value}).");
        }

        return new(Rounding.Checked(value, Scale, nameof(Cost)));
    }

    /// <summary>Unit cost of a document line: line amount ÷ base quantity.</summary>
    public static Cost PerUnit(Money amount, Quantity quantity)
    {
        if (quantity.Value <= 0m)
        {
            throw new DomainException($"Cannot derive a unit cost from quantity {quantity}.");
        }

        return Of(amount.Amount / quantity.Value);
    }

    /// <summary>Cost × quantity, rounded once to <see cref="Money"/>.</summary>
    public Money Total(Quantity quantity) => Money.Of(Value * quantity.Value);

    public int CompareTo(Cost other) => Value.CompareTo(other.Value);

    public override string ToString() => Value.ToString("0.000000", CultureInfo.InvariantCulture);

    public static bool operator <(Cost a, Cost b) => a.Value < b.Value;

    public static bool operator >(Cost a, Cost b) => a.Value > b.Value;

    public static bool operator <=(Cost a, Cost b) => a.Value <= b.Value;

    public static bool operator >=(Cost a, Cost b) => a.Value >= b.Value;
}
