using Bmp.Domain.Common;
using Bmp.Domain.Core;

namespace Bmp.Domain.Finance;

public enum GatewayMode
{
    Test,
    Live,
}

/// <summary>ERD §3.9 (platform.PaymentGateway): the providers the platform supports. Seeded; not tenant data.</summary>
public sealed class PaymentGateway
{
    public const string ThawaniCode = "THAWANI";

    /// <summary>Fixed so migrations, seeds and tests agree on it.</summary>
    public static readonly Guid ThawaniId = new("5d2c1f0a-7b9e-4a3d-9c61-0e8f3a4b7d01");

    private PaymentGateway()
    {
        Code = Name = string.Empty;
    }

    public Guid Id { get; private set; }

    public string Code { get; private set; }

    public string Name { get; private set; }

    public RecordStatus Status { get; private set; }

    public bool SupportsRefund { get; private set; }
}

/// <summary>
/// ERD §8.4 (finance.ActivityPaymentGateway), OPY-1: one Activity's account with a provider, entered by its owner. The secret
/// and the webhook secret are stored encrypted (Data Protection, AR-30) and are never mapped to a view, a log or an audit value.
/// </summary>
public sealed class ActivityPaymentGateway : TenantEntity, IHasRowVersion, IAudited
{
    private ActivityPaymentGateway()
    {
        SecretKeyProtected = string.Empty;
        WebhookSecretProtected = string.Empty;
    }

    public Guid PaymentGatewayId { get; private set; }

    public GatewayMode Mode { get; private set; }

    public string? PublishableKey { get; private set; }

    [Sensitive]
    public string SecretKeyProtected { get; private set; }

    [Sensitive]
    public string WebhookSecretProtected { get; private set; }

    public RecordStatus Status { get; private set; }

    /// <summary>Where online receipts post (PAY-2).</summary>
    public Guid FinancialAccountId { get; private set; }

    /// <summary>OPY-2, B-35: the host names the customer may be sent back to after paying, comma separated and lower case. Empty means none: nothing can be started.</summary>
    public string ReturnHosts { get; private set; } = string.Empty;

    public byte[] RowVersion { get; private set; } = [];

    public bool IsActive => Status == RecordStatus.Active;

    public static Result<ActivityPaymentGateway> Create(
        Guid gatewayId, GatewayMode mode, string? publishableKey, string protectedSecret, string protectedWebhookSecret, Guid financialAccountId, bool active,
        string? returnHosts = null)
    {
        var gateway = new ActivityPaymentGateway { PaymentGatewayId = gatewayId };
        var set = gateway.Update(mode, publishableKey, protectedSecret, protectedWebhookSecret, financialAccountId, active, returnHosts);
        return set.IsFailure ? set.Error : gateway;
    }

    /// <summary>A null or empty protected secret keeps the one already stored, so the owner never has to read a secret back to edit the rest.</summary>
    public Result Update(
        GatewayMode mode, string? publishableKey, string? protectedSecret, string? protectedWebhookSecret, Guid financialAccountId, bool active, string? returnHosts = null)
    {
        var errors = new Dictionary<string, string[]>();
        var hosts = ReturnHosts;
        if (returnHosts is not null && !TryNormalizeHosts(returnHosts, out hosts))
        {
            errors["ReturnHosts"] = ["Errors.Gateways.ReturnHostInvalid"];
        }

        if (publishableKey is { Length: > 200 })
        {
            errors["PublishableKey"] = ["Errors.Gateways.KeyTooLong"];
        }

        if (financialAccountId == Guid.Empty)
        {
            errors["FinancialAccountId"] = ["Errors.Gateways.AccountRequired"];
        }

        var secret = string.IsNullOrEmpty(protectedSecret) ? SecretKeyProtected : protectedSecret;
        var webhook = string.IsNullOrEmpty(protectedWebhookSecret) ? WebhookSecretProtected : protectedWebhookSecret;
        if (active && (secret.Length == 0 || webhook.Length == 0))
        {
            errors["SecretKey"] = ["Errors.Gateways.SecretsRequired"]; // OPY-1: an active gateway can verify its webhooks
        }

        if (errors.Count > 0)
        {
            return Error.Validation("OPY-1", "Errors.Validation", errors);
        }

        Mode = mode;
        PublishableKey = string.IsNullOrWhiteSpace(publishableKey) ? null : publishableKey.Trim();
        SecretKeyProtected = secret;
        WebhookSecretProtected = webhook;
        FinancialAccountId = financialAccountId;
        ReturnHosts = hosts;
        Status = active ? RecordStatus.Active : RecordStatus.Inactive;
        return Result.Success();
    }

    /// <summary>
    /// Host names only (no scheme, port or path), separated by commas, spaces or new lines; at most ten. Lower-cased, de-duplicated and stored comma separated.
    /// An empty text clears the list.
    /// </summary>
    public static bool TryNormalizeHosts(string text, out string normalized)
    {
        ArgumentNullException.ThrowIfNull(text);
        normalized = string.Empty;
        var hosts = text.Split([',', ';', ' ', '\n', '\r', '\t'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(h => h.ToLowerInvariant()).Distinct(StringComparer.Ordinal).ToList();
        if (hosts.Count > 10 || hosts.Any(h => h.Length > 253 || !System.Text.RegularExpressions.Regex.IsMatch(h, "^[a-z0-9]([a-z0-9-]*[a-z0-9])?(\\.[a-z0-9]([a-z0-9-]*[a-z0-9])?)*$", System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromMilliseconds(100))))
        {
            return false;
        }

        normalized = string.Join(',', hosts);
        return true;
    }

    /// <summary>OPY-2, B-35: a return address must be https on one of this business's hosts. In Test mode plain http is accepted for <c>localhost</c> only, for development.</summary>
    public bool AllowsReturnTo(Uri? address)
    {
        if (address is null || !address.IsAbsoluteUri || ReturnHosts.Length == 0)
        {
            return false;
        }

        var host = address.IdnHost.ToLowerInvariant();
        if (!ReturnHosts.Split(',').Contains(host, StringComparer.Ordinal))
        {
            return false;
        }

        return address.Scheme == Uri.UriSchemeHttps || (Mode == GatewayMode.Test && address.Scheme == Uri.UriSchemeHttp && host == "localhost");
    }
}

public enum OnlinePaymentStatus
{
    Initiated,
    Pending,
    Succeeded,
    Failed,
    Cancelled,
    Expired,
    Refunded,
}

/// <summary>
/// ERD §8.4 (finance.OnlinePaymentTransaction), OPY-2..6. The only things that move it are the provider's webhook and a
/// server-side status query; the browser coming back changes nothing. Terminal states do not change again, except that a
/// succeeded one can be fully refunded.
/// </summary>
public sealed class OnlinePaymentTransaction : TenantEntity, IHasRowVersion, IAudited
{
    private OnlinePaymentTransaction()
    {
        CurrencyCode = Reference = string.Empty;
    }

    public Guid ActivityPaymentGatewayId { get; private set; }

    /// <summary>Denormalised for the platform-wide unique key on the provider transaction id.</summary>
    public Guid PaymentGatewayId { get; private set; }

    public Guid InvoiceId { get; private set; }

    public Money Amount { get; private set; }

    public string CurrencyCode { get; private set; }

    /// <summary>Ours; sent to the provider and unique across all Activities.</summary>
    public string Reference { get; private set; }

    public string? ProviderSessionId { get; private set; }

    public string? ProviderTransactionId { get; private set; }

    public OnlinePaymentStatus Status { get; private set; }

    public DateTime ExpiresAtUtc { get; private set; }

    public DateTime? LastQueriedAtUtc { get; private set; }

    public Guid? PaymentId { get; private set; }

    public byte[] RowVersion { get; private set; } = [];

    public bool IsOpen => Status is OnlinePaymentStatus.Initiated or OnlinePaymentStatus.Pending;

    public static OnlinePaymentTransaction Initiate(
        Guid activityGatewayId, Guid gatewayId, Guid invoiceId, Money amount, string currencyCode, string reference, DateTime expiresAtUtc)
    {
        if (amount.Amount <= 0)
        {
            throw new DomainException("An online payment is for a positive amount.");
        }

        return new OnlinePaymentTransaction
        {
            ActivityPaymentGatewayId = activityGatewayId,
            PaymentGatewayId = gatewayId,
            InvoiceId = invoiceId,
            Amount = amount,
            CurrencyCode = currencyCode,
            Reference = reference,
            Status = OnlinePaymentStatus.Initiated,
            ExpiresAtUtc = expiresAtUtc,
        };
    }

    /// <summary>The provider created its checkout session.</summary>
    public void MarkPending(string providerSessionId)
    {
        ProviderSessionId = providerSessionId;
        if (Status == OnlinePaymentStatus.Initiated)
        {
            Status = OnlinePaymentStatus.Pending;
        }
    }

    public void RecordQuery(DateTime utcNow) => LastQueriedAtUtc = utcNow;

    /// <summary>
    /// OPY-5: confirmed money. A transaction that failed, was cancelled or expired can still be paid (the provider lets a customer retry inside one
    /// session, and a late success after our own expiry is real money); one that already succeeded or was refunded cannot be paid twice.
    /// </summary>
    public Result Succeed(string providerTransactionId, Guid paymentId)
    {
        if (Status is OnlinePaymentStatus.Succeeded or OnlinePaymentStatus.Refunded)
        {
            return Error.BusinessRule("OPY-4", "Errors.OnlinePayments.AlreadyFinal");
        }

        Status = OnlinePaymentStatus.Succeeded;
        ProviderTransactionId = providerTransactionId;
        PaymentId = paymentId;
        return Result.Success();
    }

    public Result Fail() => Close(OnlinePaymentStatus.Failed);

    public Result Cancel() => Close(OnlinePaymentStatus.Cancelled);

    /// <summary>OPY-6: still pending after the window, and the provider does not know it as paid.</summary>
    public Result Expire() => Close(OnlinePaymentStatus.Expired);

    /// <summary>OPY-8: the whole amount went back, confirmed by the provider.</summary>
    public Result MarkRefunded()
    {
        if (Status != OnlinePaymentStatus.Succeeded)
        {
            return Error.BusinessRule("OPY-8", "Errors.OnlinePayments.NotRefundable");
        }

        Status = OnlinePaymentStatus.Refunded;
        return Result.Success();
    }

    private Result Close(OnlinePaymentStatus status)
    {
        if (!IsOpen)
        {
            return Error.BusinessRule("OPY-4", "Errors.OnlinePayments.AlreadyFinal");
        }

        Status = status;
        return Result.Success();
    }
}

public enum OnlineRefundStatus
{
    Requested,
    Succeeded,
    Failed,
}

/// <summary>ERD §8.4 (finance.OnlineRefund), OPY-8: the local refund payment exists only after the provider confirmed.</summary>
public sealed class OnlineRefund : TenantEntity, IHasRowVersion, IAudited
{
    private OnlineRefund()
    {
        Reason = string.Empty;
    }

    public Guid OnlinePaymentTransactionId { get; private set; }

    public Money Amount { get; private set; }

    public string? ProviderRefundId { get; private set; }

    public OnlineRefundStatus Status { get; private set; }

    public Guid? RefundPaymentId { get; private set; }

    public string Reason { get; private set; }

    public byte[] RowVersion { get; private set; } = [];

    public static OnlineRefund Request(Guid transactionId, Money amount, string reason) =>
        new() { OnlinePaymentTransactionId = transactionId, Amount = amount, Reason = reason.Trim(), Status = OnlineRefundStatus.Requested };

    public void Succeed(string? providerRefundId, Guid refundPaymentId)
    {
        ProviderRefundId = providerRefundId;
        RefundPaymentId = refundPaymentId;
        Status = OnlineRefundStatus.Succeeded;
    }

    public void Fail(string? providerRefundId)
    {
        ProviderRefundId = providerRefundId;
        Status = OnlineRefundStatus.Failed;
    }
}

public enum WebhookProcessingStatus
{
    Received,
    Processed,
    Duplicate,
    Rejected,

    /// <summary>The Activity is suspended or cancelled: stored, not applied (OPY-7).</summary>
    Deferred,
    ManualReview,
}

/// <summary>
/// ERD §8.4 (finance.PaymentWebhookEvent), E-12: every webhook the platform received, whatever became of it. Platform-level
/// because the Activity is not known until the reference is resolved. The payload is stored with secrets masked (R25).
/// </summary>
public sealed class PaymentWebhookEvent : Entity
{
    private PaymentWebhookEvent()
    {
        ProviderEventId = PayloadJson = string.Empty;
    }

    public Guid PaymentGatewayId { get; private set; }

    public string ProviderEventId { get; private set; }

    public Guid? ActivityId { get; private set; }

    public Guid? OnlinePaymentTransactionId { get; private set; }

    public DateTime ReceivedAtUtc { get; private set; }

    public bool SignatureValid { get; private set; }

    public string PayloadJson { get; private set; }

    public WebhookProcessingStatus ProcessingStatus { get; private set; }

    public string? ProcessingError { get; private set; }

    public DateTime? ProcessedAtUtc { get; private set; }

    public static PaymentWebhookEvent Receive(Guid gatewayId, string providerEventId, string maskedPayload, DateTime utcNow) => new()
    {
        PaymentGatewayId = gatewayId,
        ProviderEventId = providerEventId,
        PayloadJson = maskedPayload,
        ReceivedAtUtc = utcNow,
        ProcessingStatus = WebhookProcessingStatus.Received,
    };

    public void Resolve(Guid? activityId, Guid? transactionId, bool signatureValid)
    {
        ActivityId = activityId;
        OnlinePaymentTransactionId = transactionId;
        SignatureValid = signatureValid;
    }

    /// <summary>The one change an event ever gets (the processor's verdict).</summary>
    public void Finish(WebhookProcessingStatus status, string? error, DateTime utcNow)
    {
        ProcessingStatus = status;
        ProcessingError = error is { Length: > 1000 } ? error[..1000] : error;
        ProcessedAtUtc = utcNow;
    }
}
