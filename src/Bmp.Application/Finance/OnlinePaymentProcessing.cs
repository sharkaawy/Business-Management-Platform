using System.Security.Cryptography;
using System.Text;
using Bmp.Application.Abstractions;
using Bmp.Application.Inventory;
using Bmp.Application.Purchasing;
using Bmp.Domain.Common;
using Bmp.Domain.Core;
using Bmp.Domain.Finance;
using Bmp.Domain.Numbering;
using Bmp.Domain.Platform;
using Bmp.Domain.Sales;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Bmp.Application.Finance;

public static class OnlinePaymentRules
{
    /// <summary>OPY-6: a pending online transaction older than this is re-queried at the provider, then expired.</summary>
    public const int PendingExpiryHours = 24;

    /// <summary>OPY-7: how long a webhook held for an inactive Activity waits for it to come back before it is flagged for manual review.</summary>
    public const int DeferredRetentionDays = 7;
}

public enum ApplyOutcome
{
    /// <summary>The transaction moved (paid, failed or cancelled).</summary>
    Applied,

    /// <summary>The provider says it is still pending: nothing to do yet.</summary>
    NoChange,

    /// <summary>The transaction was already settled one way or the other; a late or repeated message changes nothing.</summary>
    AlreadyFinal,

    /// <summary>OPY-3: amount, currency or reference does not match what we asked for. Nothing was applied.</summary>
    Mismatch,
}

public sealed record ApplyResult(ApplyOutcome Outcome, string? Detail = null);

internal static class OnlineGatewaySupport
{
    public static async Task<(ProviderCredentials Credentials, string WebhookSecret, ActivityPaymentGateway Gateway)> LoadAsync(
        IAppDbContext db, ISecretProtector protector, Guid activityId, Guid activityGatewayId, CancellationToken cancellationToken)
    {
        var gateway = await db.Set<ActivityPaymentGateway>().AsNoTracking().SingleAsync(g => g.Id == activityGatewayId, cancellationToken);
        var credentials = new ProviderCredentials(gateway.Mode, protector.Unprotect(activityId, gateway.SecretKeyProtected), gateway.PublishableKey);
        var webhookSecret = protector.Unprotect(activityId, gateway.WebhookSecretProtected);
        return (credentials, webhookSecret, gateway);
    }
}

/// <summary>
/// OPY-5: the one place that turns what a provider says into money. Used by the webhook, the status query and the expiry job, so
/// all three agree. Runs inside an Activity's tenant scope and a transaction. The browser coming back never gets here (OPY-2).
/// </summary>
public sealed class OnlinePaymentApplier(IAppDbContext db, ITenantContext tenant, IClock clock, IDocumentNumbers numbers, IAuditWriter audit)
{
    public async Task<ApplyResult> ApplyAsync(OnlinePaymentTransaction transaction, ProviderPaymentStatus status, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(transaction);
        ArgumentNullException.ThrowIfNull(status);

        // A success may still arrive for a transaction that failed, was cancelled or expired (see OnlinePaymentTransaction.Succeed); nothing else may change a closed one.
        var paidAfterClose = status.State == ProviderPaymentState.Succeeded && transaction.Status is not (OnlinePaymentStatus.Succeeded or OnlinePaymentStatus.Refunded);
        if (!transaction.IsOpen && !paidAfterClose)
        {
            return new ApplyResult(ApplyOutcome.AlreadyFinal, $"The transaction is already {transaction.Status}.");
        }

        // OPY-3: what the provider reports must be what we asked for.
        if (status.Reference is not null && !string.Equals(status.Reference, transaction.Reference, StringComparison.Ordinal))
        {
            return new ApplyResult(ApplyOutcome.Mismatch, "Reference does not match.");
        }

        if (status.Amount is { } amount && amount != transaction.Amount.Amount)
        {
            return new ApplyResult(ApplyOutcome.Mismatch, "Amount does not match.");
        }

        if (status.CurrencyCode is { } currency && !string.Equals(currency, transaction.CurrencyCode, StringComparison.OrdinalIgnoreCase))
        {
            return new ApplyResult(ApplyOutcome.Mismatch, "Currency does not match.");
        }

        switch (status.State)
        {
            case ProviderPaymentState.Pending:
                return new ApplyResult(ApplyOutcome.NoChange);
            case ProviderPaymentState.Failed:
                transaction.Fail();
                audit.Record("OnlinePayment.Failed", nameof(OnlinePaymentTransaction), transaction.Id.ToString());
                return new ApplyResult(ApplyOutcome.Applied);
            case ProviderPaymentState.Cancelled:
                transaction.Cancel();
                audit.Record("OnlinePayment.Cancelled", nameof(OnlinePaymentTransaction), transaction.Id.ToString());
                return new ApplyResult(ApplyOutcome.Applied);
        }

        // Succeeded: the money is real only when the provider also said how much, in what currency and under which transaction id.
        if (status.Amount is null || status.CurrencyCode is null || string.IsNullOrWhiteSpace(status.ProviderTransactionId))
        {
            return new ApplyResult(ApplyOutcome.Mismatch, "A success must state the amount, the currency and the provider transaction id.");
        }

        var providerTransactionId = status.ProviderTransactionId.Trim();
        var gateway = await db.Set<ActivityPaymentGateway>().AsNoTracking().SingleAsync(g => g.Id == transaction.ActivityPaymentGatewayId, cancellationToken);
        var invoice = await db.Set<SalesInvoice>().SingleAsync(i => i.Id == transaction.InvoiceId, cancellationToken);
        var account = await db.Set<FinancialAccount>().SingleAsync(a => a.Id == gateway.FinancialAccountId, cancellationToken);
        var today = await InventorySupport.TodayAsync(db, tenant, clock, cancellationToken);
        var now = clock.UtcNow.UtcDateTime;

        var display = await numbers.NextAsync(DocumentType.Payment, invoice.BranchId, cancellationToken: cancellationToken);
        var payment = Payment.CreateOnline(
            invoice.CustomerId, invoice.BranchId, account.Id, transaction.Amount, today, providerTransactionId, transaction.Id,
            PurchaseInvoiceSupport.CounterOf(display), display);
        if (payment.IsFailure)
        {
            return new ApplyResult(ApplyOutcome.Mismatch, payment.Error.Code);
        }

        db.Set<Payment>().Add(payment.Value);
        PaymentSupport.PostToAccount(db, account, payment.Value, today);

        // Settle the invoice with what it still owes. If it was paid another way meanwhile, the rest stays on the payment as credit (PAY-6).
        var owed = Money.Max(invoice.Balance, Money.Zero);
        var toAllocate = Money.Min(payment.Value.Amount, owed);
        if (invoice.Status.IsOpen() && toAllocate.Amount > 0)
        {
            await PaymentSupport.AllocateAsync(db, payment.Value, invoice.Id, toAllocate, now, cancellationToken);
        }

        var succeeded = transaction.Succeed(providerTransactionId, payment.Value.Id);
        if (succeeded.IsFailure)
        {
            return new ApplyResult(ApplyOutcome.AlreadyFinal, succeeded.Error.Code);
        }

        audit.Record(
            "OnlinePayment.Succeeded", nameof(OnlinePaymentTransaction), transaction.Id.ToString(),
            newValues: new { Payment = display, Amount = transaction.Amount.Amount, Allocated = payment.Value.AllocatedAmount.Amount });
        return new ApplyResult(ApplyOutcome.Applied);
    }
}

/// <summary>OPY-3, OPY-6: asks the provider what happened to a transaction and applies the answer; with <c>expire</c>, a still-pending one is closed.</summary>
public sealed class OnlinePaymentSync(
    IAppDbContext db, ITenantContext tenant, IPaymentProviderFactory providers, ISecretProtector protector, OnlinePaymentApplier applier, IClock clock)
{
    public async Task<ApplyResult> SyncAsync(OnlinePaymentTransaction transaction, bool expireWhenPending, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(transaction);
        if (!transaction.IsOpen)
        {
            return new ApplyResult(ApplyOutcome.AlreadyFinal);
        }

        var (credentials, _, _) = await OnlineGatewaySupport.LoadAsync(db, protector, tenant.ActivityId, transaction.ActivityPaymentGatewayId, cancellationToken);
        var code = await db.Set<PaymentGateway>().AsNoTracking().Where(g => g.Id == transaction.PaymentGatewayId).Select(g => g.Code).SingleAsync(cancellationToken);
        var provider = providers.Get(code);

        ProviderPaymentStatus? status = transaction.ProviderSessionId is null ? null : await provider.QueryAsync(credentials, transaction.ProviderSessionId, cancellationToken);
        transaction.RecordQuery(clock.UtcNow.UtcDateTime);

        if (status is null || status.State == ProviderPaymentState.Pending)
        {
            if (expireWhenPending)
            {
                transaction.Expire();
                return new ApplyResult(ApplyOutcome.Applied, "Expired");
            }

            return new ApplyResult(ApplyOutcome.NoChange);
        }

        // The provider's answer to a query about this very session carries the session's reference only in the webhook; here we trust our own row.
        return await applier.ApplyAsync(transaction, status with { Reference = transaction.Reference }, cancellationToken);
    }
}

public enum WebhookOutcome
{
    Processed,
    Duplicate,
    Rejected,
    Deferred,
    ManualReview,
    UnknownGateway,
}

public sealed record WebhookResult(WebhookOutcome Outcome, string? Detail = null);

/// <summary>
/// OPY-2..5, OPY-7, R22..R26. Runs outside any tenant. Verify the signature with the owning Activity's webhook secret, then claim the event id
/// (the unique insert is the idempotency gate), then check amount, currency and reference, then apply in one transaction. Every delivery is
/// kept in <c>PaymentWebhookEvent</c> with its verdict; a payload is stored with secrets masked and never logged.
/// </summary>
public sealed class PaymentWebhookProcessor(
    IAppDbContext db,
    ITenantContext tenant,
    ITenantScope scope,
    ITransactionRunner transactions,
    IPaymentProviderFactory providers,
    ISecretProtector protector,
    IOnlineTransactionLookup lookup,
    OnlinePaymentApplier applier,
    IClock clock,
    ILogger<PaymentWebhookProcessor> logger)
{
    public async Task<WebhookResult> ProcessAsync(string gatewayCode, string rawBody, IReadOnlyDictionary<string, string> headers, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(rawBody);
        ArgumentNullException.ThrowIfNull(headers);

        if (tenant.HasTenant)
        {
            throw new InvalidOperationException("The webhook processor runs outside any tenant context.");
        }

        if (!providers.Supports(gatewayCode))
        {
            return new WebhookResult(WebhookOutcome.UnknownGateway);
        }

        var gateway = await db.Set<PaymentGateway>().AsNoTracking().SingleOrDefaultAsync(g => g.Code == gatewayCode, cancellationToken);
        if (gateway is null || gateway.Status != RecordStatus.Active)
        {
            return new WebhookResult(WebhookOutcome.UnknownGateway);
        }

        var provider = providers.Get(gatewayCode);
        var masked = provider.MaskPayload(rawBody);
        var notification = provider.ParseWebhook(rawBody);
        if (notification is null)
        {
            return await StoreRejectedAsync(gateway.Id, masked, null, null, false, "The payload could not be understood.", cancellationToken);
        }

        var target = await lookup.FindByReferenceAsync(notification.Reference, cancellationToken);
        if (target is null)
        {
            // R24: an unknown reference has no secret to verify against, so it is never trusted.
            return await StoreRejectedAsync(gateway.Id, masked, null, null, false, "Unknown reference.", cancellationToken);
        }

        using var _ = scope.BeginPlatform(target.ActivityId);

        var transaction = await db.Set<OnlinePaymentTransaction>().AsNoTracking().SingleAsync(t => t.Id == target.TransactionId, cancellationToken);
        var (credentials, webhookSecret, _) = await OnlineGatewaySupport.LoadAsync(db, protector, target.ActivityId, transaction.ActivityPaymentGatewayId, cancellationToken);

        // OPY-3, R24: nothing below happens unless the signature holds. This comes BEFORE the event id is claimed: otherwise a forged
        // delivery could take the id of the genuine event and make the real one look like a duplicate.
        if (!provider.VerifyWebhook(rawBody, headers, webhookSecret))
        {
            logger.LogWarning("A webhook for gateway {Gateway} was rejected: invalid signature", gatewayCode);
            return await StoreRejectedAsync(gateway.Id, masked, target.ActivityId, target.TransactionId, false, "Invalid signature.", cancellationToken);
        }

        // OPY-4: claim the event id. A second delivery of the same event hits the unique index and is acknowledged, not applied.
        var eventId = notification.EventId is { Length: > 0 and <= 100 } id ? id : "unparsed:" + Hash(rawBody);
        var record = PaymentWebhookEvent.Receive(gateway.Id, eventId, masked, clock.UtcNow.UtcDateTime);
        record.Resolve(target.ActivityId, target.TransactionId, true);
        db.Set<PaymentWebhookEvent>().Add(record);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            db.DiscardChanges();
            logger.LogInformation("A duplicate webhook event for gateway {Gateway} was acknowledged", gatewayCode);
            return new WebhookResult(WebhookOutcome.Duplicate);
        }

        var recordId = record.Id;
        db.DiscardChanges();

        // OPY-7, R26: a suspended or cancelled Activity does not take new money records; the event waits.
        var activityStatus = await db.Set<Activity>().AsNoTracking().Where(a => a.Id == target.ActivityId).Select(a => a.Status).SingleAsync(cancellationToken);
        if (activityStatus is not (ActivityStatus.Active or ActivityStatus.PendingApproval))
        {
            return await FinishAsync(recordId, target.ActivityId, target.TransactionId, true, WebhookProcessingStatus.Deferred, $"The Activity is {activityStatus}.", WebhookOutcome.Deferred, cancellationToken);
        }

        var claimed = notification.Payment with { Reference = notification.Reference };
        if (claimed.State == ProviderPaymentState.Succeeded)
        {
            var confirmation = await ConfirmSuccessAsync(provider, credentials, transaction, claimed, cancellationToken);
            if (confirmation.Problem is not null)
            {
                return await FinishAsync(
                    recordId, target.ActivityId, target.TransactionId, true,
                    confirmation.Mismatch ? WebhookProcessingStatus.Rejected : WebhookProcessingStatus.ManualReview, confirmation.Problem,
                    confirmation.Mismatch ? WebhookOutcome.Rejected : WebhookOutcome.ManualReview, cancellationToken);
            }

            claimed = confirmation.Status!;
        }

        var applied = await ApplyWithRetryAsync(target.TransactionId, claimed, cancellationToken);
        db.DiscardChanges();
        return applied.Outcome switch
        {
            ApplyOutcome.Applied or ApplyOutcome.NoChange or ApplyOutcome.AlreadyFinal =>
                await FinishAsync(recordId, target.ActivityId, target.TransactionId, true, WebhookProcessingStatus.Processed, applied.Outcome == ApplyOutcome.Applied ? null : applied.Detail, WebhookOutcome.Processed, cancellationToken),
            _ => await FinishAsync(recordId, target.ActivityId, target.TransactionId, true, WebhookProcessingStatus.Rejected, applied.Detail, WebhookOutcome.Rejected, cancellationToken),
        };
    }

    private async Task<ApplyResult> ApplyWithRetryAsync(Guid transactionId, ProviderPaymentStatus status, CancellationToken cancellationToken)
    {
        ApplyResult applied = new(ApplyOutcome.Mismatch, "Not processed.");
        for (var attempt = 0; attempt < 3; attempt++)
        {
            try
            {
                applied = await transactions.RunAsync(
                    async ct =>
                    {
                        var current = await db.Set<OnlinePaymentTransaction>().SingleAsync(t => t.Id == transactionId, ct);
                        var result = await applier.ApplyAsync(current, status, ct);
                        if (result.Outcome == ApplyOutcome.Applied)
                        {
                            await db.SaveChangesAsync(ct);
                        }

                        return result;
                    },
                    r => r.Outcome == ApplyOutcome.Applied,
                    cancellationToken);
                break;
            }
            catch (DbUpdateException)
            {
                // Another delivery moved the same transaction first (row version, or the unique provider transaction id): look again, and it will be final.
                db.DiscardChanges();
            }
        }

        return applied;
    }

    /// <summary>
    /// A signed webhook says a payment succeeded; the provider's own answer decides. The session status is asked server to server (OPY-3), so what is
    /// recorded is what the provider reports, not what the message claims. A claim that disagrees with the provider about the amount is a mismatch.
    /// </summary>
    private static async Task<(ProviderPaymentStatus? Status, string? Problem, bool Mismatch)> ConfirmSuccessAsync(
        IPaymentProvider provider, ProviderCredentials credentials, OnlinePaymentTransaction transaction, ProviderPaymentStatus claimed, CancellationToken cancellationToken)
    {
        if (transaction.ProviderSessionId is null)
        {
            return (null, "The transaction has no provider session to confirm.", false);
        }

        ProviderPaymentStatus? reported;
        try
        {
            reported = await provider.QueryAsync(credentials, transaction.ProviderSessionId, cancellationToken);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return (null, "The provider could not be asked to confirm the payment; the status check will settle it.", false);
        }

        if (reported is null || reported.State != ProviderPaymentState.Succeeded)
        {
            return (null, "The provider does not report this payment as paid yet; the status check will settle it.", false);
        }

        if (claimed.Amount is { } said && reported.Amount is { } actual && said != actual)
        {
            return (null, "The webhook and the provider disagree about the amount.", true);
        }

        if (claimed.CurrencyCode is { } said_currency && reported.CurrencyCode is { } actual_currency && !string.Equals(said_currency, actual_currency, StringComparison.OrdinalIgnoreCase))
        {
            return (null, "The webhook and the provider disagree about the currency.", true);
        }

        return (reported with { Reference = transaction.Reference }, null, false);
    }

    /// <summary>
    /// OPY-7: events held for a suspended or cancelled Activity are applied once it is writable again, if they are still inside the retention window;
    /// older ones are flagged for manual review. The signature was checked when the event arrived, so the stored (masked) payload is read again, not re-verified.
    /// </summary>
    public async Task<int> ReprocessDeferredAsync(CancellationToken cancellationToken = default)
    {
        if (tenant.HasTenant)
        {
            throw new InvalidOperationException("The webhook processor runs outside any tenant context.");
        }

        var cutoff = clock.UtcNow.UtcDateTime.AddDays(-OnlinePaymentRules.DeferredRetentionDays);
        var held = await db.Set<PaymentWebhookEvent>().AsNoTracking()
            .Where(e => e.ProcessingStatus == WebhookProcessingStatus.Deferred && e.ActivityId != null && e.OnlinePaymentTransactionId != null)
            .OrderBy(e => e.ReceivedAtUtc)
            .Select(e => new { e.Id, ActivityId = e.ActivityId!.Value, TransactionId = e.OnlinePaymentTransactionId!.Value, e.PaymentGatewayId, e.PayloadJson, e.ReceivedAtUtc })
            .ToListAsync(cancellationToken);

        var handled = 0;
        foreach (var item in held)
        {
            try
            {
                var status = await db.Set<Activity>().AsNoTracking().Where(a => a.Id == item.ActivityId).Select(a => a.Status).SingleAsync(cancellationToken);
                if (status is not (ActivityStatus.Active or ActivityStatus.PendingApproval))
                {
                    if (item.ReceivedAtUtc < cutoff)
                    {
                        await FinishAsync(item.Id, item.ActivityId, item.TransactionId, true, WebhookProcessingStatus.ManualReview, "The Activity stayed inactive past the retention window.", WebhookOutcome.ManualReview, cancellationToken);
                        handled++;
                    }

                    continue;
                }

                var code = await db.Set<PaymentGateway>().AsNoTracking().Where(g => g.Id == item.PaymentGatewayId).Select(g => g.Code).SingleAsync(cancellationToken);
                var notification = providers.Get(code).ParseWebhook(item.PayloadJson);
                if (notification is null)
                {
                    await FinishAsync(item.Id, item.ActivityId, item.TransactionId, true, WebhookProcessingStatus.ManualReview, "The stored payload could not be read again.", WebhookOutcome.ManualReview, cancellationToken);
                    handled++;
                    continue;
                }

                using var _ = scope.BeginPlatform(item.ActivityId);
                var claimed = notification.Payment with { Reference = notification.Reference };
                if (claimed.State == ProviderPaymentState.Succeeded)
                {
                    var heldTransaction = await db.Set<OnlinePaymentTransaction>().AsNoTracking().SingleAsync(t => t.Id == item.TransactionId, cancellationToken);
                    var (credentials, _, _) = await OnlineGatewaySupport.LoadAsync(db, protector, item.ActivityId, heldTransaction.ActivityPaymentGatewayId, cancellationToken);
                    var confirmation = await ConfirmSuccessAsync(providers.Get(code), credentials, heldTransaction, claimed, cancellationToken);
                    if (confirmation.Problem is not null)
                    {
                        await FinishAsync(item.Id, item.ActivityId, item.TransactionId, true, WebhookProcessingStatus.ManualReview, confirmation.Problem, WebhookOutcome.ManualReview, cancellationToken);
                        handled++;
                        continue;
                    }

                    claimed = confirmation.Status!;
                }

                var applied = await ApplyWithRetryAsync(item.TransactionId, claimed, cancellationToken);
                db.DiscardChanges();
                var ok = applied.Outcome is ApplyOutcome.Applied or ApplyOutcome.NoChange or ApplyOutcome.AlreadyFinal;
                await FinishAsync(
                    item.Id, item.ActivityId, item.TransactionId, true, ok ? WebhookProcessingStatus.Processed : WebhookProcessingStatus.ManualReview,
                    ok ? "Applied after the Activity became active again." : applied.Detail, ok ? WebhookOutcome.Processed : WebhookOutcome.ManualReview, cancellationToken);
                handled++;
            }
            finally
            {
                db.DiscardChanges();
            }
        }

        return handled;
    }

    /// <summary>Keeps a delivery that was not accepted, as evidence, under an id of its own so it can never stand in for a genuine event.</summary>
    private async Task<WebhookResult> StoreRejectedAsync(
        Guid gatewayId, string maskedPayload, Guid? activityId, Guid? transactionId, bool signatureValid, string detail, CancellationToken cancellationToken)
    {
        db.DiscardChanges();
        var record = PaymentWebhookEvent.Receive(gatewayId, "rejected:" + Guid.NewGuid().ToString("N"), maskedPayload, clock.UtcNow.UtcDateTime);
        record.Resolve(activityId, transactionId, signatureValid);
        record.Finish(WebhookProcessingStatus.Rejected, detail, clock.UtcNow.UtcDateTime);
        db.Set<PaymentWebhookEvent>().Add(record);
        await db.SaveChangesAsync(cancellationToken);
        db.DiscardChanges();
        return new WebhookResult(WebhookOutcome.Rejected, detail);
    }

    private async Task<WebhookResult> FinishAsync(
        Guid recordId, Guid? activityId, Guid? transactionId, bool signatureValid, WebhookProcessingStatus status, string? detail, WebhookOutcome outcome, CancellationToken cancellationToken)
    {
        db.DiscardChanges();
        var record = await db.Set<PaymentWebhookEvent>().SingleAsync(e => e.Id == recordId, cancellationToken);
        record.Resolve(activityId, transactionId, signatureValid);
        record.Finish(status, detail, clock.UtcNow.UtcDateTime);
        await db.SaveChangesAsync(cancellationToken);
        db.DiscardChanges();
        return new WebhookResult(outcome, detail);
    }

    private static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)))[..32];
}

public sealed record OnlinePaymentExpiryResult(int Examined, int Paid, int Expired, int StillPending);

/// <summary>
/// OPY-6. Runs by schedule in the Jobs host, outside any tenant. Every open transaction past its window is asked about at the provider:
/// paid ones are applied, the rest expire. Idempotent: a transaction is only picked while open, and a second run finds it final.
/// </summary>
public sealed class OnlinePaymentExpiryJob(
    IAppDbContext db, ITenantContext tenant, ITenantScope scope, ITransactionRunner transactions, IOnlineTransactionLookup lookup, OnlinePaymentSync sync, PaymentWebhookProcessor webhooks, IClock clock)
{
    public async Task<OnlinePaymentExpiryResult> RunAsync(CancellationToken cancellationToken = default)
    {
        if (tenant.HasTenant)
        {
            throw new InvalidOperationException("The online payment expiry job runs outside any tenant context.");
        }

        await webhooks.ReprocessDeferredAsync(cancellationToken); // OPY-7
        var due = await lookup.FindOpenExpiredAsync(clock.UtcNow.UtcDateTime, 200, cancellationToken);
        int paid = 0, expired = 0, pending = 0;
        foreach (var item in due)
        {
            try
            {
                using var _ = scope.BeginPlatform(item.ActivityId);
                var result = await transactions.RunAsync(
                    async ct =>
                    {
                        var transaction = await db.Set<OnlinePaymentTransaction>().SingleAsync(t => t.Id == item.TransactionId, ct);
                        var outcome = await sync.SyncAsync(transaction, expireWhenPending: true, ct);
                        await db.SaveChangesAsync(ct);
                        return outcome;
                    },
                    r => r.Outcome is ApplyOutcome.Applied,
                    cancellationToken);
                switch (result)
                {
                    case { Outcome: ApplyOutcome.Applied, Detail: "Expired" }:
                        expired++;
                        break;
                    case { Outcome: ApplyOutcome.Applied }:
                        paid++;
                        break;
                    default:
                        pending++;
                        break;
                }
            }
            catch (DbUpdateConcurrencyException)
            {
                pending++; // a webhook got there first; the next run sees it final
            }
            finally
            {
                db.DiscardChanges();
            }
        }

        return new OnlinePaymentExpiryResult(due.Count, paid, expired, pending);
    }
}
