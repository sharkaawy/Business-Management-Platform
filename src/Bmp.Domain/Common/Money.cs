using System.Globalization;

namespace Bmp.Domain.Common;

/// <summary>
/// An amount in the Activity currency, always held at 3 decimals (D7, GEN-4). Every way of producing a
/// <see cref="Money"/> rounds half away from zero, so a line is rounded once and totals are sums of
/// rounded lines (TAX-5). Multi-currency is out of scope (INV-12).
/// </summary>
public readonly record struct Money : IComparable<Money>
{
    public const int Scale = 3;

    private Money(decimal amount) => Amount = amount;

    public decimal Amount { get; }

    public static Money Zero => default;

    public bool IsZero => Amount == 0m;

    public bool IsNegative => Amount < 0m;

    /// <summary>Rounds to 3 decimals, half away from zero.</summary>
    public static Money Of(decimal amount) => new(Rounding.Checked(amount, Scale, nameof(Money)));

    public static Money Sum(IEnumerable<Money> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        var total = 0m;
        foreach (var value in values)
        {
            total += value.Amount;
        }

        return Of(total);
    }

    /// <summary>Amount × factor (quantity, rate), rounded once.</summary>
    public Money Multiply(decimal factor) => Of(Amount * factor);

    /// <summary>The percentage of this amount, rounded once: <c>Percent(5m)</c> is 5%.</summary>
    public Money Percent(decimal percent) => Of(Amount * percent / 100m);

    public Money Abs() => new(Math.Abs(Amount));

    public static Money Min(Money a, Money b) => a <= b ? a : b;

    public static Money Max(Money a, Money b) => a >= b ? a : b;

    public int CompareTo(Money other) => Amount.CompareTo(other.Amount);

    public override string ToString() => Amount.ToString("0.000", CultureInfo.InvariantCulture);

#pragma warning disable CA2225 // Named alternates: Of, Sum, Multiply, Negate.
    public static Money operator +(Money a, Money b) => Of(a.Amount + b.Amount);

    public static Money operator -(Money a, Money b) => Of(a.Amount - b.Amount);

    public static Money operator -(Money a) => new(-a.Amount);
#pragma warning restore CA2225

    public static Money Negate(Money a) => -a;

    public static Money Add(Money a, Money b) => a + b;

    public static Money Subtract(Money a, Money b) => a - b;

    public static bool operator <(Money a, Money b) => a.Amount < b.Amount;

    public static bool operator >(Money a, Money b) => a.Amount > b.Amount;

    public static bool operator <=(Money a, Money b) => a.Amount <= b.Amount;

    public static bool operator >=(Money a, Money b) => a.Amount >= b.Amount;
}
