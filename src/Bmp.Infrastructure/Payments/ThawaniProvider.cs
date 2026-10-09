using System.Globalization;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Bmp.Application.Abstractions;
using Bmp.Application.Finance;
using Bmp.Domain.Finance;

namespace Bmp.Infrastructure.Payments;

/// <summary>
/// The Thawani Pay adapter (checkout sessions, payments, refunds, signed webhooks). Everything that is specific to Thawani is in this class:
/// URLs, field names, amounts in baisa and the webhook signing scheme.
///
/// UNVERIFIED AGAINST THE LIVE API. The field names and the signature scheme below follow Thawani's public documentation as it was known
/// when this was written, and are covered by tests against fixture payloads, not by calls to Thawani. Before going live, check them
/// against the current Thawani documentation and one test-mode payment, in this class only.
/// </summary>
internal sealed class ThawaniProvider(IHttpClientFactory httpClients, IClock clock) : IPaymentProvider
{
    public const string HttpClientName = "thawani";

    /// <summary>A webhook older than this is refused, so a captured one cannot be replayed later.</summary>
    internal static readonly TimeSpan SignatureTolerance = TimeSpan.FromMinutes(10);

    private const string ApiKeyHeader = "thawani-api-key";
    private const string SignatureHeader = "thawani-signature";
    private const string TimestampHeader = "thawani-timestamp";

    private static readonly string[] SecretWords = ["secret", "key", "token", "password", "signature", "authorization"];

    public string Code => PaymentGateway.ThawaniCode;

    public async Task<CheckoutSession> CreateCheckoutAsync(CheckoutRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        RequireOmr(request.CurrencyCode);

        var body = new JsonObject
        {
            ["client_reference_id"] = request.Reference,
            ["mode"] = "payment",
            ["products"] = new JsonArray(new JsonObject { ["name"] = Trim(request.Description, 40), ["quantity"] = 1, ["unit_amount"] = ToBaisa(request.Amount) }),
            ["success_url"] = request.SuccessUrl.ToString(),
            ["cancel_url"] = request.CancelUrl.ToString(),
            ["metadata"] = new JsonObject { ["reference"] = request.Reference },
        };

        using var message = new HttpRequestMessage(HttpMethod.Post, Url(request.Credentials.Mode, "checkout/session")) { Content = JsonContent.Create(body) };
        var json = await SendAsync(message, request.Credentials, cancellationToken);
        var sessionId = Str(json?["data"]?["session_id"]);
        if (string.IsNullOrWhiteSpace(sessionId))
        {
            throw new HttpRequestException("The provider did not return a checkout session.");
        }

        var publishable = request.Credentials.PublishableKey ?? string.Empty;
        return new CheckoutSession(sessionId, new Uri($"{PayHost(request.Credentials.Mode)}/pay/{Uri.EscapeDataString(sessionId)}?key={Uri.EscapeDataString(publishable)}"));
    }

    public async Task<ProviderPaymentStatus?> QueryAsync(ProviderCredentials credentials, string providerSessionId, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(credentials);

        using var message = new HttpRequestMessage(HttpMethod.Get, Url(credentials.Mode, $"checkout/session/{Uri.EscapeDataString(providerSessionId)}"));
        JsonNode? json;
        try
        {
            json = await SendAsync(message, credentials, cancellationToken);
        }
        catch (HttpRequestException ex) when (ex.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            return null;
        }

        if (json is not JsonObject root || root["data"] is not JsonObject data)
        {
            return null;
        }

        var state = StateOf(Str(data["payment_status"]));
        var reference = Str(data["client_reference_id"]);
        var amount = FromBaisa(data["total_amount"]);
        string? paymentId = null;
        if (state == ProviderPaymentState.Succeeded)
        {
            paymentId = await PaymentIdAsync(credentials, Str(data["invoice"]), cancellationToken) ?? providerSessionId;
        }

        return new ProviderPaymentStatus(state, paymentId, amount, amount is null ? null : "OMR", reference);
    }

    public async Task<ProviderRefundResult> RefundAsync(ProviderRefundRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var body = new JsonObject
        {
            ["payment_id"] = request.ProviderTransactionId,
            ["amount"] = ToBaisa(request.Amount),
            ["reason"] = Trim(request.Reason, 200),
            ["metadata"] = new JsonObject { ["reference"] = request.Reference },
        };
        using var message = new HttpRequestMessage(HttpMethod.Post, Url(request.Credentials.Mode, "refunds")) { Content = JsonContent.Create(body) };
        JsonNode? json;
        try
        {
            json = await SendAsync(message, request.Credentials, cancellationToken);
        }
        catch (HttpRequestException ex) when (ex.StatusCode is System.Net.HttpStatusCode.BadRequest or System.Net.HttpStatusCode.UnprocessableEntity)
        {
            return new ProviderRefundResult(null, ProviderRefundState.Failed);
        }

        var data = (json as JsonObject)?["data"] as JsonObject;
        var refundId = Str(data?["refund_id"]);
        var status = (Str(data?["status"]) ?? string.Empty).ToUpperInvariant();
        var state = status switch
        {
            "SUCCEEDED" or "COMPLETED" or "REFUNDED" or "SUCCESS" => ProviderRefundState.Succeeded,
            "PENDING" or "PROCESSING" or "REQUESTED" => ProviderRefundState.Pending,
            _ => ProviderRefundState.Failed,
        };
        return new ProviderRefundResult(refundId, state);
    }

    /// <summary>HMAC-SHA256 (hex) over <c>{body}-{timestamp}</c> with the Activity's webhook secret, compared in constant time; stale timestamps are refused.</summary>
    public bool VerifyWebhook(string rawBody, IReadOnlyDictionary<string, string> headers, string webhookSecret)
    {
        ArgumentNullException.ThrowIfNull(rawBody);
        ArgumentNullException.ThrowIfNull(headers);

        var signature = Header(headers, SignatureHeader);
        var timestamp = Header(headers, TimestampHeader);
        if (string.IsNullOrWhiteSpace(signature) || string.IsNullOrWhiteSpace(timestamp) || string.IsNullOrEmpty(webhookSecret))
        {
            return false;
        }

        if (!long.TryParse(timestamp, NumberStyles.None, CultureInfo.InvariantCulture, out var seconds))
        {
            return false;
        }

        var age = clock.UtcNow - DateTimeOffset.FromUnixTimeSeconds(seconds);
        if (age > SignatureTolerance || age < -SignatureTolerance)
        {
            return false;
        }

        var expected = Sign(webhookSecret, timestamp, rawBody);
        return CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(expected), Encoding.ASCII.GetBytes(signature.Trim().ToLowerInvariant()));
    }

    /// <summary>The signature a correct sender would produce. Public to the tests so they sign fixture payloads the same way.</summary>
    internal static string Sign(string webhookSecret, string timestamp, string rawBody)
    {
        var hash = HMACSHA256.HashData(Encoding.UTF8.GetBytes(webhookSecret), Encoding.UTF8.GetBytes($"{rawBody}-{timestamp}"));
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    public WebhookNotification? ParseWebhook(string rawBody)
    {
        JsonNode? root;
        try
        {
            root = JsonNode.Parse(rawBody);
        }
        catch (JsonException)
        {
            return null;
        }

        if (root is not JsonObject)
        {
            return null;
        }

        var data = root["data"];
        var reference = Str((data as JsonObject)?["client_reference_id"]);
        var sessionId = Str((data as JsonObject)?["session_id"]);
        var eventType = Str(root["event_type"]);
        if (data is not JsonObject || string.IsNullOrWhiteSpace(reference) || string.IsNullOrWhiteSpace(sessionId) || string.IsNullOrWhiteSpace(eventType))
        {
            return null;
        }

        var status = Str(data["payment_status"]);
        var state = status is null ? StateOfEvent(eventType) : StateOf(status);

        // An id of the event if the provider sends one; otherwise the same logical event always gets the same id, so a redelivery is a duplicate (OPY-4).
        var eventId = Str(root?["id"]) is { Length: > 0 } given ? given : $"{eventType}:{sessionId}:{status}";
        var paymentId = Str(data["payment_id"]);
        var amount = FromBaisa(data["total_amount"]);
        var currency = Str(data["currency"]) ?? (amount is null ? null : "OMR");
        return new WebhookNotification(eventId, reference, new ProviderPaymentStatus(state, paymentId, amount, currency, reference));
    }

    public string MaskPayload(string rawBody)
    {
        try
        {
            var node = JsonNode.Parse(rawBody);
            Mask(node);
            return node?.ToJsonString() ?? "null";
        }
        catch (JsonException)
        {
            return "\"[unparseable payload omitted]\"";
        }
    }

    private static void Mask(JsonNode? node)
    {
        switch (node)
        {
            case JsonObject obj:
                foreach (var key in obj.Select(p => p.Key).ToList())
                {
                    if (SecretWords.Any(w => key.Contains(w, StringComparison.OrdinalIgnoreCase)) && obj[key] is JsonValue)
                    {
                        obj[key] = "***";
                    }
                    else
                    {
                        Mask(obj[key]);
                    }
                }

                break;
            case JsonArray array:
                foreach (var item in array)
                {
                    Mask(item);
                }

                break;
        }
    }

    private async Task<JsonNode?> SendAsync(HttpRequestMessage message, ProviderCredentials credentials, CancellationToken cancellationToken)
    {
        message.Headers.Add(ApiKeyHeader, credentials.SecretKey);
        var client = httpClients.CreateClient(HttpClientName);
        using var response = await client.SendAsync(message, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            // The body is deliberately not part of the exception: it may echo request details.
            throw new HttpRequestException($"The provider answered {(int)response.StatusCode}.", null, response.StatusCode);
        }

        var text = await response.Content.ReadAsStringAsync(cancellationToken);
        var node = string.IsNullOrWhiteSpace(text) ? null : JsonNode.Parse(text);
        if (node is JsonObject envelope && envelope["success"] is JsonValue ok && ok.TryGetValue<bool>(out var worked) && !worked)
        {
            throw new HttpRequestException("The provider reported that the call failed.", null, System.Net.HttpStatusCode.BadRequest);
        }

        return node;
    }

    private async Task<string?> PaymentIdAsync(ProviderCredentials credentials, string? checkoutInvoice, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(checkoutInvoice))
        {
            return null;
        }

        try
        {
            using var message = new HttpRequestMessage(HttpMethod.Get, Url(credentials.Mode, $"payments?checkout_invoice={Uri.EscapeDataString(checkoutInvoice)}"));
            var json = await SendAsync(message, credentials, cancellationToken);
            if (json?["data"] is not JsonArray payments)
            {
                return null;
            }

            var paid = payments.OfType<JsonObject>().FirstOrDefault(p => string.Equals(Str(p["status"]), "successful", StringComparison.OrdinalIgnoreCase));
            return paid is null ? null : Str(paid["payment_id"]) ?? Str(paid["id"]);
        }
        catch (HttpRequestException)
        {
            return null;
        }
    }

    private static ProviderPaymentState StateOfEvent(string eventType) => eventType.ToLowerInvariant() switch
    {
        "checkout.completed" or "payment.succeeded" => ProviderPaymentState.Succeeded,
        "payment.failed" => ProviderPaymentState.Failed,
        _ => ProviderPaymentState.Pending,
    };

    private static ProviderPaymentState StateOf(string? status) => (status ?? string.Empty).ToLowerInvariant() switch
    {
        "paid" => ProviderPaymentState.Succeeded,
        "cancelled" or "canceled" => ProviderPaymentState.Cancelled,
        "failed" or "expired" => ProviderPaymentState.Failed,
        _ => ProviderPaymentState.Pending,
    };

    private static string? Header(IReadOnlyDictionary<string, string> headers, string name) =>
        headers.FirstOrDefault(h => string.Equals(h.Key, name, StringComparison.OrdinalIgnoreCase)).Value;

    private static void RequireOmr(string currency)
    {
        if (!string.Equals(currency, "OMR", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Thawani takes Omani rials only.");
        }
    }

    /// <summary>Thawani amounts are whole baisa (1 OMR = 1000 baisa).</summary>
    private static long ToBaisa(decimal omr) => decimal.ToInt64(Bmp.Domain.Common.Money.Of(omr).Amount * 1000m);

    private static decimal? FromBaisa(JsonNode? node)
    {
        if (node is not JsonValue value)
        {
            return null;
        }

        if (value.TryGetValue<long>(out var l))
        {
            return l / 1000m;
        }

        if (value.TryGetValue<decimal>(out var d))
        {
            return d / 1000m;
        }

        return value.TryGetValue<string>(out var text) && decimal.TryParse(text, System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var parsed) ? parsed / 1000m : null;
    }

    private static string? Str(JsonNode? node) => node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    private static string Trim(string value, int max) => value.Length <= max ? value : value[..max];

    private static string PayHost(GatewayMode mode) => mode == GatewayMode.Live ? "https://checkout.thawani.om" : "https://uatcheckout.thawani.om";

    private static Uri Url(GatewayMode mode, string path) => new($"{PayHost(mode)}/api/v1/{path}");
}

internal sealed class PaymentProviderFactory(IEnumerable<IPaymentProvider> providers) : IPaymentProviderFactory
{
    private readonly Dictionary<string, IPaymentProvider> _byCode = providers.ToDictionary(p => p.Code, StringComparer.OrdinalIgnoreCase);

    public bool Supports(string code) => _byCode.ContainsKey(code);

    public IPaymentProvider Get(string code) =>
        _byCode.TryGetValue(code, out var provider) ? provider : throw new InvalidOperationException($"No payment provider is registered under '{code}'.");
}
