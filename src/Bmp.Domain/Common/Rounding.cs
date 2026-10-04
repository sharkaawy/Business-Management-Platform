namespace Bmp.Domain.Common;

/// <summary>
/// The one place that rounds decimals (D7, R10): half away from zero. Used by <see cref="Money"/>,
/// <see cref="Cost"/> and <see cref="Quantity"/>; banned everywhere else.
/// </summary>
internal static class Rounding
{
#pragma warning disable RS0030 // The allowed rounding helper (D7).
    public static decimal AwayFromZero(decimal value, int decimals) =>
        Math.Round(value, decimals, MidpointRounding.AwayFromZero);
#pragma warning restore RS0030

    /// <summary>Largest magnitude that fits <c>decimal(18, scale)</c>.</summary>
    public static decimal MaxFor(int scale) => scale switch
    {
        3 => 999_999_999_999_999.999m,
        6 => 999_999_999_999.999999m,
        _ => throw new ArgumentOutOfRangeException(nameof(scale)),
    };

    public static decimal Checked(decimal value, int scale, string type)
    {
        var rounded = AwayFromZero(value, scale);
        if (Math.Abs(rounded) > MaxFor(scale))
        {
            throw new DomainException($"{type} {rounded} exceeds decimal(18,{scale}).");
        }

        return rounded;
    }
}
