using Bmp.Domain.Common;

namespace Bmp.Domain.Tests.Common;

/// <summary>D7, GEN-4, TAX-5, R10.</summary>
public sealed class MoneyTests
{
    [Theory]
    [InlineData("1.0005", "1.001")]
    [InlineData("1.0004", "1.000")]
    [InlineData("-1.0005", "-1.001")]
    [InlineData("2.5", "2.500")]
    [InlineData("0", "0.000")]
    public void Rounds_half_away_from_zero_to_three_decimals(string input, string expected)
    {
        Money.Of(decimal.Parse(input, System.Globalization.CultureInfo.InvariantCulture)).ToString().ShouldBe(expected);
    }

    [Fact]
    public void Line_rounding_then_sum_differs_from_rounding_the_sum()
    {
        // TAX-5: tax is rounded per line, then summed.
        var lines = new[] { Money.Of(0.1m), Money.Of(0.1m), Money.Of(0.1m) }.Select(l => l.Percent(5m)).ToList();

        lines.ShouldAllBe(l => l == Money.Of(0.005m));
        Money.Sum(lines).ShouldBe(Money.Of(0.015m));
        Money.Of(0.3m).Percent(5m).ShouldBe(Money.Of(0.015m));
    }

    [Fact]
    public void Percent_of_odd_amount_rounds_once()
    {
        Money.Of(10.123m).Percent(5m).ShouldBe(Money.Of(0.506m)); // 0.50615
    }

    [Fact]
    public void Multiply_rounds_once()
    {
        Money.Of(1.333m).Multiply(3m).ShouldBe(Money.Of(3.999m));
        Money.Of(0.125m).Multiply(0.5m).ShouldBe(Money.Of(0.063m)); // 0.0625 → away from zero
    }

    [Fact]
    public void Arithmetic_and_comparison()
    {
        var a = Money.Of(5m);
        var b = Money.Of(2.25m);

        (a + b).ShouldBe(Money.Of(7.25m));
        (a - b).ShouldBe(Money.Of(2.75m));
        (-a).IsNegative.ShouldBeTrue();
        (a > b).ShouldBeTrue();
        Money.Min(a, b).ShouldBe(b);
        Money.Zero.IsZero.ShouldBeTrue();
    }

    [Fact]
    public void Rejects_values_beyond_decimal_18_3()
    {
        Should.Throw<DomainException>(() => Money.Of(1_000_000_000_000_000m));
    }
}
