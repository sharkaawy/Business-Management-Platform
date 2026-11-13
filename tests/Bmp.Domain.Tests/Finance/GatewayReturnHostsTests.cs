using Bmp.Domain.Finance;

namespace Bmp.Domain.Tests.Finance;

/// <summary>OPY-2, B-35: where a customer may be sent back to after paying.</summary>
public sealed class GatewayReturnHostsTests
{
    private static ActivityPaymentGateway Gateway(string? hosts, GatewayMode mode = GatewayMode.Live) =>
        ActivityPaymentGateway.Create(Guid.NewGuid(), mode, null, "protected-secret", "protected-webhook", Guid.NewGuid(), true, hosts).Value;

    [Theory]
    [InlineData("Shop.Example.com", "shop.example.com")]
    [InlineData("a.example, b.example;a.example\nc.example", "a.example,b.example,c.example")]
    [InlineData("", "")]
    [InlineData("   ", "")]
    public void Hosts_are_lower_cased_split_and_de_duplicated(string text, string expected)
    {
        ActivityPaymentGateway.TryNormalizeHosts(text, out var normalized).ShouldBeTrue();
        normalized.ShouldBe(expected);
    }

    [Theory]
    [InlineData("https://shop.example/")]
    [InlineData("shop.example:8443")]
    [InlineData("shop.example/pay")]
    [InlineData("-bad.example")]
    [InlineData("bad_host.example")]
    [InlineData("a.example,b.example,c.example,d.example,e.example,f.example,g.example,h.example,i.example,j.example,k.example")]
    public void Addresses_ports_paths_and_too_many_hosts_are_refused(string text)
    {
        ActivityPaymentGateway.TryNormalizeHosts(text, out _).ShouldBeFalse();
        ActivityPaymentGateway.Create(Guid.NewGuid(), GatewayMode.Test, null, "s", "w", Guid.NewGuid(), true, text).Error!.Code.ShouldBe("OPY-1");
    }

    [Fact]
    public void Only_https_on_a_named_host_is_a_valid_return_address()
    {
        var gateway = Gateway("shop.example, app.example");

        gateway.AllowsReturnTo(new Uri("https://shop.example/pay/return")).ShouldBeTrue();
        gateway.AllowsReturnTo(new Uri("https://APP.example/x?y=1")).ShouldBeTrue();
        gateway.AllowsReturnTo(new Uri("http://shop.example/pay")).ShouldBeFalse();
        gateway.AllowsReturnTo(new Uri("https://evil.example/pay")).ShouldBeFalse();
        gateway.AllowsReturnTo(new Uri("https://shop.example.evil.example/pay")).ShouldBeFalse();
        gateway.AllowsReturnTo(new Uri("https://evil.example/shop.example")).ShouldBeFalse();
        gateway.AllowsReturnTo(null).ShouldBeFalse();
    }

    [Fact]
    public void With_no_hosts_nothing_is_allowed_and_a_missing_value_keeps_the_stored_list()
    {
        Gateway(null).AllowsReturnTo(new Uri("https://shop.example/")).ShouldBeFalse();

        var gateway = Gateway("shop.example");
        gateway.Update(GatewayMode.Live, null, null, null, Guid.NewGuid(), true).IsSuccess.ShouldBeTrue(); // returnHosts: null keeps it
        gateway.ReturnHosts.ShouldBe("shop.example");
        gateway.Update(GatewayMode.Live, null, null, null, Guid.NewGuid(), true, string.Empty).IsSuccess.ShouldBeTrue(); // empty clears it
        gateway.ReturnHosts.ShouldBe(string.Empty);
    }

    [Fact]
    public void Plain_http_is_accepted_for_localhost_in_test_mode_only()
    {
        Gateway("localhost", GatewayMode.Test).AllowsReturnTo(new Uri("http://localhost:5000/pay/return")).ShouldBeTrue();
        Gateway("localhost", GatewayMode.Live).AllowsReturnTo(new Uri("http://localhost:5000/pay/return")).ShouldBeFalse();
        Gateway("shop.example", GatewayMode.Test).AllowsReturnTo(new Uri("http://shop.example/pay")).ShouldBeFalse();
    }
}
