using Bmp.Domain.Common;

namespace Bmp.Domain.Tests.Common;

/// <summary>CN-001 (E-3), STK-4, STK-7, STK-14, R8.</summary>
public sealed class CostAndQuantityTests
{
    [Fact]
    public void Cost_keeps_six_decimals()
    {
        Cost.Of(1.2345675m).Value.ShouldBe(1.234568m);
    }

    [Fact]
    public void Cost_cannot_be_negative()
    {
        Should.Throw<DomainException>(() => Cost.Of(-0.000001m));
    }

    [Fact]
    public void Cost_total_rounds_once_to_money()
    {
        Cost.Of(0.333333m).Total(Quantity.Of(3m)).ShouldBe(Money.Of(1.000m)); // 0.999999
    }

    [Fact]
    public void Unit_cost_from_line_amount()
    {
        Cost.PerUnit(Money.Of(10m), Quantity.Of(3m)).ShouldBe(Cost.Of(3.333333m));
    }

    [Theory]
    [InlineData("1.5")]
    [InlineData("0.001")]
    [InlineData("12345")]
    public void Quantity_accepts_up_to_three_decimals(string value)
    {
        var d = decimal.Parse(value, System.Globalization.CultureInfo.InvariantCulture);
        Quantity.Of(d).Value.ShouldBe(d);
    }

    [Fact]
    public void Quantity_rejects_more_than_three_decimals_instead_of_rounding()
    {
        Quantity.HasValidScale(1.0001m).ShouldBeFalse();
        Should.Throw<DomainException>(() => Quantity.Of(1.0001m));
    }

    [Fact]
    public void Base_conversion_multiplies_by_factor_and_rounds_once()
    {
        Quantity.Of(2m).ToBase(12m).ShouldBe(Quantity.Of(24m));
        Quantity.Of(1m).ToBase(0.333333m).ShouldBe(Quantity.Of(0.333m));
        Should.Throw<DomainException>(() => Quantity.Of(1m).ToBase(0m));
    }

    [Fact]
    public void Quantity_arithmetic()
    {
        (Quantity.Of(1.5m) - Quantity.Of(2m)).IsNegative.ShouldBeTrue();
        (Quantity.Of(1.5m) + Quantity.Of(2m)).ShouldBe(Quantity.Of(3.5m));
    }
}
