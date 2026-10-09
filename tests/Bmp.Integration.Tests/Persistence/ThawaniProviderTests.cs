using Bmp.Application.Finance;
using Bmp.Infrastructure.Payments;
using Bmp.Integration.Tests.Infrastructure;

namespace Bmp.Integration.Tests.Persistence;

/// <summary>The pure parts of the Thawani adapter: signature check, parsing and masking, on fixed payloads (no network).</summary>
public sealed class ThawaniProviderTests
{
    private const string Secret = "whsec_unit_test_secret";
    private static readonly DateTimeOffset Now = new(2026, 10, 9, 12, 0, 0, TimeSpan.Zero);

    private readonly FakeClock _clock = new() { UtcNow = Now };
    private readonly ThawaniProvider _provider;

    public ThawaniProviderTests() => _provider = new ThawaniProvider(null!, _clock);

    private const string Body =
        """{"event_type":"checkout.completed","data":{"session_id":"sess_1","client_reference_id":"BMP-1","payment_status":"paid","total_amount":31500,"payment_id":"pay_1","currency":"OMR"}}""";

    private Dictionary<string, string> Headers(string body, string secret = Secret, TimeSpan? age = null, string name = "Thawani-Signature")
    {
        var timestamp = (Now - (age ?? TimeSpan.Zero)).ToUnixTimeSeconds().ToString();
        return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["Thawani-Timestamp"] = timestamp, [name] = ThawaniProvider.Sign(secret, timestamp, body) };
    }

    [Fact]
    public void A_correctly_signed_fresh_body_verifies_whatever_the_header_case()
    {
        _provider.VerifyWebhook(Body, Headers(Body), Secret).ShouldBeTrue();
        _provider.VerifyWebhook(Body, Headers(Body, name: "THAWANI-SIGNATURE"), Secret).ShouldBeTrue();
        _provider.VerifyWebhook(Body, Headers(Body, age: TimeSpan.FromMinutes(9)), Secret).ShouldBeTrue();
    }

    [Fact]
    public void The_signature_is_the_hex_hmac_of_the_body_a_hyphen_and_the_timestamp()
    {
        // The scheme a working Thawani integration uses: hash_hmac('sha256', body . '-' . timestamp, secret), hex.
        var expected = Convert.ToHexString(System.Security.Cryptography.HMACSHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes(Secret), System.Text.Encoding.UTF8.GetBytes("{\"a\":1}-1760000000"))).ToLowerInvariant();

        ThawaniProvider.Sign(Secret, "1760000000", "{\"a\":1}").ShouldBe(expected);
    }

    [Theory]
    [InlineData("checkout.completed", ProviderPaymentState.Succeeded)]
    [InlineData("payment.succeeded", ProviderPaymentState.Succeeded)]
    [InlineData("payment.failed", ProviderPaymentState.Failed)]
    [InlineData("checkout.created", ProviderPaymentState.Pending)]
    [InlineData("payment.pending", ProviderPaymentState.Pending)]
    public void With_no_payment_status_in_the_message_the_event_type_decides_and_nothing_else_is_assumed(string eventType, ProviderPaymentState expected)
    {
        var notification = _provider.ParseWebhook($$$"""{"event_type":"{{{eventType}}}","data":{"session_id":"sess_1","client_reference_id":"BMP-1"}}""")!;

        (notification.Payment.State, notification.Payment.Amount, notification.Payment.ProviderTransactionId).ShouldBe((expected, null, null));
    }

    [Theory]
    [InlineData("wrong-secret", 0, false)]
    [InlineData(Secret, 11, true)]
    [InlineData(Secret, -11, true)]
    public void A_wrong_secret_or_a_stale_or_future_timestamp_does_not_verify(string secret, int minutesOld, bool correctSecret)
    {
        var headers = Headers(Body, secret, TimeSpan.FromMinutes(minutesOld));

        _provider.VerifyWebhook(Body, headers, Secret).ShouldBeFalse(correctSecret ? "timestamp outside the window" : "wrong secret");
    }

    [Fact]
    public void A_changed_body_a_missing_header_or_an_empty_secret_does_not_verify()
    {
        var headers = Headers(Body);

        _provider.VerifyWebhook(Body.Replace("31500", "1"), headers, Secret).ShouldBeFalse();
        _provider.VerifyWebhook(Body, new Dictionary<string, string>(), Secret).ShouldBeFalse();
        _provider.VerifyWebhook(Body, new Dictionary<string, string> { ["thawani-signature"] = "abc", ["thawani-timestamp"] = "not-a-number" }, Secret).ShouldBeFalse();
        _provider.VerifyWebhook(Body, headers, string.Empty).ShouldBeFalse();
    }

    [Fact]
    public void A_paid_event_is_parsed_into_the_amount_in_rials_and_a_stable_event_id()
    {
        var notification = _provider.ParseWebhook(Body)!;

        notification.Reference.ShouldBe("BMP-1");
        notification.EventId.ShouldBe("checkout.completed:sess_1:paid");
        (notification.Payment.State, notification.Payment.Amount, notification.Payment.CurrencyCode, notification.Payment.ProviderTransactionId)
            .ShouldBe((ProviderPaymentState.Succeeded, 31.5m, "OMR", "pay_1"));
        _provider.ParseWebhook(Body)!.EventId.ShouldBe(notification.EventId); // a redelivery is the same event
        _provider.ParseWebhook(Body.Replace("\"event_type\"", "\"id\":\"evt_9\",\"event_type\""))!.EventId.ShouldBe("evt_9");
    }

    [Theory]
    [InlineData("cancelled", ProviderPaymentState.Cancelled)]
    [InlineData("failed", ProviderPaymentState.Failed)]
    [InlineData("unpaid", ProviderPaymentState.Pending)]
    public void Other_statuses_map_to_the_other_states(string status, ProviderPaymentState expected) =>
        _provider.ParseWebhook(Body.Replace("\"paid\"", $"\"{status}\""))!.Payment.State.ShouldBe(expected);

    [Theory]
    [InlineData("{ not json")]
    [InlineData("""{"event_type":"x","data":{"session_id":"s"}}""")]
    [InlineData("""{"data":{"session_id":"s","client_reference_id":"r"}}""")]
    [InlineData("[]")]
    public void Anything_that_cannot_be_understood_parses_to_null(string body) => _provider.ParseWebhook(body).ShouldBeNull();

    [Fact]
    public void Masking_hides_every_secret_looking_value_at_any_depth_and_never_throws()
    {
        var masked = _provider.MaskPayload("""{"api_key":"sk_live_1","data":{"token":"t","nested":[{"Authorization":"Bearer x","ok":"visible"}],"client_reference_id":"BMP-1"}}""");

        masked.ShouldNotContain("sk_live_1");
        masked.ShouldNotContain("Bearer x");
        masked.ShouldNotContain("\"t\"");
        masked.ShouldContain("visible");
        masked.ShouldContain("BMP-1");
        _provider.MaskPayload("{ not json").ShouldNotContain("not json");
    }
}
