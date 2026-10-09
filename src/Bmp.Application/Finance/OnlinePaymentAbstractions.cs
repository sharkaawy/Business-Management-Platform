using Bmp.Domain.Finance;

namespace Bmp.Application.Finance;

/// <summary>OPY-1, AR-30: encrypts a gateway secret for one Activity. A value protected for one Activity does not open for another.</summary>
public interface ISecretProtector
{
    string Protect(Guid activityId, string plainText);

    string Unprotect(Guid activityId, string protectedValue);
}

/// <summary>What a provider call needs to act for one Activity. Built per call from the decrypted secret; never stored, logged or returned.</summary>
public sealed record ProviderCredentials(GatewayMode Mode, string SecretKey, string? PublishableKey)
{
    public override string ToString() => $"ProviderCredentials({Mode})"; // never print the secret
}

public sealed record CheckoutRequest(ProviderCredentials Credentials, string Reference, decimal Amount, string CurrencyCode, string Description, Uri SuccessUrl, Uri CancelUrl);

public sealed record CheckoutSession(string SessionId, Uri RedirectUrl);

public enum ProviderPaymentState
{
    Pending,
    Succeeded,
    Failed,
    Cancelled,
}

/// <summary>What the provider reports about a payment, from a status query or a webhook. A null amount or currency means the provider did not say.</summary>
public sealed record ProviderPaymentStatus(ProviderPaymentState State, string? ProviderTransactionId, decimal? Amount, string? CurrencyCode, string? Reference);

public enum ProviderRefundState
{
    Pending,
    Succeeded,
    Failed,
}

public sealed record ProviderRefundRequest(ProviderCredentials Credentials, string ProviderTransactionId, decimal Amount, string Reason, string Reference);

public sealed record ProviderRefundResult(string? ProviderRefundId, ProviderRefundState State);

/// <summary>A verified-or-not webhook, parsed. <see cref="EventId"/> is the provider's id for this delivery's event (OPY-4).</summary>
public sealed record WebhookNotification(string EventId, string Reference, ProviderPaymentStatus Payment);

/// <summary>One payment provider. Everything provider-specific (URLs, field names, the signing scheme) lives behind this.</summary>
public interface IPaymentProvider
{
    string Code { get; }

    Task<CheckoutSession> CreateCheckoutAsync(CheckoutRequest request, CancellationToken cancellationToken = default);

    /// <summary>OPY-3, OPY-6: the server-to-server status of a checkout. Null when the provider does not know the session.</summary>
    Task<ProviderPaymentStatus?> QueryAsync(ProviderCredentials credentials, string providerSessionId, CancellationToken cancellationToken = default);

    Task<ProviderRefundResult> RefundAsync(ProviderRefundRequest request, CancellationToken cancellationToken = default);

    /// <summary>OPY-3: true only when the signature over the raw body, made with this Activity's webhook secret, matches. Constant-time.</summary>
    bool VerifyWebhook(string rawBody, IReadOnlyDictionary<string, string> headers, string webhookSecret);

    /// <summary>Reads the payload without trusting it. Null when it cannot be understood.</summary>
    WebhookNotification? ParseWebhook(string rawBody);

    /// <summary>The payload with anything secret-looking masked, safe to store (R25).</summary>
    string MaskPayload(string rawBody);
}

public interface IPaymentProviderFactory
{
    /// <exception cref="InvalidOperationException">No provider is registered under that code.</exception>
    IPaymentProvider Get(string code);

    bool Supports(string code);
}

/// <summary>A transaction found without a tenant: which Activity owns it.</summary>
public sealed record OnlineTransactionRef(Guid ActivityId, Guid TransactionId);

/// <summary>
/// AR-23: the cross-tenant reads the online payment flow needs, kept in one allowlisted class. A webhook arrives before its
/// Activity is known, and the expiry job has to find open transactions across Activities; everything after runs in the
/// Activity's own tenant scope.
/// </summary>
public interface IOnlineTransactionLookup
{
    Task<OnlineTransactionRef?> FindByReferenceAsync(string reference, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<OnlineTransactionRef>> FindOpenExpiredAsync(DateTime utcNow, int take, CancellationToken cancellationToken = default);
}
