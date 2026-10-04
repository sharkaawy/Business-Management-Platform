using System.Globalization;

namespace Bmp.Domain.Common;

/// <summary>
/// A quantity at up to 3 decimals (<c>decimal(18,3)</c>). Entered quantities are never rounded silently:
/// more than 3 decimals is rejected. Conversion to the base unit rounds once (STK-4, MST-5).
/// </summary>
public readonly record struct Quantity : IComparable<Quantity>
{
    public const int Scale = 3;

    private Quantity(decimal value) => Value = value;

    public decimal Value { get; }

    public static Quantity Zero => default;

    public bool IsPositive => Value > 0m;

    public bool IsNegative => Value < 0m;

    /// <summary>An exact quantity. Throws if it has more than 3 decimals; validators reject that first.</summary>
    public static Quantity Of(decimal value)
    {
        if (!HasValidScale(value))
        {
            throw new DomainException($"Quantity {value} has more than {Scale} decimals.");
        }

        return new(Rounding.Checked(value, Scale, nameof(Quantity)));
    }

    /// <summary>For validators: true when <paramref name="value"/> fits without rounding.</summary>
    public static bool HasValidScale(decimal value) => Rounding.AwayFromZero(value, Scale) == value;

    /// <summary>Converts a document-unit quantity to the base unit with the unit's conversion factor.</summary>
    public Quantity ToBase(decimal conversionFactor)
    {
        if (conversionFactor <= 0m)
        {
            throw new DomainException($"Conversion factor must be positive ({conversionFactor}).");
        }

        return new(Rounding.Checked(Value * conversionFactor, Scale, nameof(Quantity)));
    }

    public int CompareTo(Quantity other) => Value.CompareTo(other.Value);

    public override string ToString() => Value.ToString("0.###", CultureInfo.InvariantCulture);

#pragma warning disable CA2225 // Named alternates: Add, Subtract, Negate.
    public static Quantity operator +(Quantity a, Quantity b) => new(Rounding.Checked(a.Value + b.Value, Scale, nameof(Quantity)));

    public static Quantity operator -(Quantity a, Quantity b) => new(Rounding.Checked(a.Value - b.Value, Scale, nameof(Quantity)));

    public static Quantity operator -(Quantity a) => new(-a.Value);
#pragma warning restore CA2225

    public static Quantity Add(Quantity a, Quantity b) => a + b;

    public static Quantity Subtract(Quantity a, Quantity b) => a - b;

    public static Quantity Negate(Quantity a) => -a;

    public static bool operator <(Quantity a, Quantity b) => a.Value < b.Value;

    public static bool operator >(Quantity a, Quantity b) => a.Value > b.Value;

    public static bool operator <=(Quantity a, Quantity b) => a.Value <= b.Value;

    public static bool operator >=(Quantity a, Quantity b) => a.Value >= b.Value;
}
