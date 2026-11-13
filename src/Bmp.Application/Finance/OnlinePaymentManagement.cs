using Bmp.Application.Abstractions;
using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Authorization;
using Bmp.Application.Inventory;
using Bmp.Domain.Common;
using Bmp.Domain.Core;
using Bmp.Domain.Finance;
using Bmp.Domain.Platform;
using Bmp.Domain.Sales;
using Microsoft.EntityFrameworkCore;

namespace Bmp.Application.Finance;

// ---- Gateway settings (OPY-1) -------------------------------------------------------------------------------------

/// <summary>What an owner may see of a gateway. There is no secret in it, only whether one is set (OPY-1, R25).</summary>
public sealed record GatewaySettingsView(
    string GatewayCode, bool Configured, GatewayMode Mode, string? PublishableKey, bool HasSecretKey, bool HasWebhookSecret, Guid? FinancialAccountId, bool Active,
    string ReturnHosts = "");

public sealed record GetGatewaySettingsQuery(string GatewayCode) : IQuery<Result<GatewaySettingsView>>;

/// <summary>
/// Saves the Activity's own credentials with a provider. The secrets are write-only: a blank value keeps the stored one, and nothing
/// that is stored is ever sent back. <c>ReturnHosts</c> (B-35) lists the hosts a customer may be sent back to after paying; null keeps the stored list.
/// </summary>
public sealed record SaveGatewaySettingsCommand(
    string GatewayCode, GatewayMode Mode, string? PublishableKey, string? SecretKey, string? WebhookSecret, Guid FinancialAccountId, bool Active, string? ReturnHosts = null) : ICommand<Result>
{
    public override string ToString() => $"SaveGatewaySettingsCommand({GatewayCode}, {Mode})"; // the record's default would print the secrets
}

[RequiresPermission(Permissions.OnlinePayments.ManageGateway)]
[RequiresModule(ModuleCodes.OnlinePayments)]
public sealed class GetGatewaySettingsHandler(IAppDbContext db) : IHandler<GetGatewaySettingsQuery, Result<GatewaySettingsView>>
{
    public async Task<Result<GatewaySettingsView>> HandleAsync(GetGatewaySettingsQuery request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var gateway = await db.Set<PaymentGateway>().AsNoTracking().SingleOrDefaultAsync(g => g.Code == request.GatewayCode, cancellationToken);
        if (gateway is null)
        {
            return Error.NotFound("OPY-1", "Errors.Gateways.NotFound");
        }

        var own = await db.Set<ActivityPaymentGateway>().AsNoTracking().SingleOrDefaultAsync(g => g.PaymentGatewayId == gateway.Id, cancellationToken);
        return own is null
            ? new GatewaySettingsView(gateway.Code, false, GatewayMode.Test, null, false, false, null, false)
            : new GatewaySettingsView(gateway.Code, true, own.Mode, own.PublishableKey, own.SecretKeyProtected.Length > 0, own.WebhookSecretProtected.Length > 0, own.FinancialAccountId, own.IsActive, own.ReturnHosts);
    }
}

[RequiresPermission(Permissions.OnlinePayments.ManageGateway)]
[RequiresModule(ModuleCodes.OnlinePayments)]
public sealed class SaveGatewaySettingsHandler(IAppDbContext db, ITenantContext tenant, ISecretProtector protector, IAuditWriter audit) : IHandler<SaveGatewaySettingsCommand, Result>
{
    public async Task<Result> HandleAsync(SaveGatewaySettingsCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var gateway = await db.Set<PaymentGateway>().AsNoTracking().SingleOrDefaultAsync(g => g.Code == request.GatewayCode, cancellationToken);
        if (gateway is null || gateway.Status != RecordStatus.Active)
        {
            return Error.NotFound("OPY-1", "Errors.Gateways.NotFound");
        }

        var accountId = request.FinancialAccountId;
        if (!await db.Set<FinancialAccount>().AnyAsync(a => a.Id == accountId && a.Status == RecordStatus.Active, cancellationToken))
        {
            return Error.NotFound("PAY-2", "Errors.Accounts.NotFound");
        }

        var secret = string.IsNullOrWhiteSpace(request.SecretKey) ? null : protector.Protect(tenant.ActivityId, request.SecretKey.Trim());
        var webhook = string.IsNullOrWhiteSpace(request.WebhookSecret) ? null : protector.Protect(tenant.ActivityId, request.WebhookSecret.Trim());

        var own = await db.Set<ActivityPaymentGateway>().SingleOrDefaultAsync(g => g.PaymentGatewayId == gateway.Id, cancellationToken);
        if (own is null)
        {
            var created = ActivityPaymentGateway.Create(gateway.Id, request.Mode, request.PublishableKey, secret ?? string.Empty, webhook ?? string.Empty, accountId, request.Active, request.ReturnHosts);
            if (created.IsFailure)
            {
                return created.Error;
            }

            db.Set<ActivityPaymentGateway>().Add(created.Value);
        }
        else
        {
            var updated = own.Update(request.Mode, request.PublishableKey, secret, webhook, accountId, request.Active, request.ReturnHosts);
            if (updated.IsFailure)
            {
                return updated;
            }
        }

        // Only facts, never values: whether a secret was replaced is recorded, the secret is not.
        audit.Record(
            "Gateway.Saved", nameof(ActivityPaymentGateway), gateway.Code,
            newValues: new { request.Mode, request.Active, SecretChanged = secret is not null, WebhookSecretChanged = webhook is not null, ReturnHosts = request.ReturnHosts is null ? null : "changed" });
        await db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}

// ---- Paying an invoice online (OPY-2) -----------------------------------------------------------------------------

/// <summary>Starts a checkout for what an issued invoice still owes. The URLs are where the provider sends the customer back; coming back changes nothing (OPY-2).</summary>
public sealed record InitiateOnlinePaymentCommand(Guid InvoiceId, string GatewayCode, Uri SuccessUrl, Uri CancelUrl) : ICommand<Result<InitiatedOnlinePayment>>;

public sealed record InitiatedOnlinePayment(Guid TransactionId, string Reference, Uri RedirectUrl);

/// <summary>Informational status for the page the customer lands on after the provider (OPY-2). It reads our own record only.</summary>
public sealed record GetOnlinePaymentQuery(string Reference) : IQuery<Result<OnlinePaymentView>>;

public sealed record OnlinePaymentView(
    Guid Id, string Reference, OnlinePaymentStatus Status, decimal Amount, string CurrencyCode, Guid InvoiceId, string? InvoiceNumber, Guid? PaymentId, DateTime ExpiresAtUtc);

/// <summary>OPY-3: asks the provider, server to server, what became of a checkout, and applies the answer.</summary>
public sealed record RefreshOnlinePaymentCommand(Guid TransactionId) : ICommand<Result<OnlinePaymentView>>;

[RequiresPermission(Permissions.OnlinePayments.Initiate)]
[RequiresModule(ModuleCodes.OnlinePayments)]
public sealed class InitiateOnlinePaymentHandler(
    IAppDbContext db, ITenantContext tenant, IBranchAccess branches, IPaymentProviderFactory providers, ISecretProtector protector, IClock clock, IAuditWriter audit)
    : IHandler<InitiateOnlinePaymentCommand, Result<InitiatedOnlinePayment>>
{
    public async Task<Result<InitiatedOnlinePayment>> HandleAsync(InitiateOnlinePaymentCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (request.SuccessUrl is null || request.CancelUrl is null || !request.SuccessUrl.IsAbsoluteUri || !request.CancelUrl.IsAbsoluteUri)
        {
            return Error.Validation("OPY-2", "Errors.Validation", new Dictionary<string, string[]> { ["SuccessUrl"] = ["Errors.OnlinePayments.UrlInvalid"] });
        }

        var invoice = await db.Set<SalesInvoice>().AsNoTracking().SingleOrDefaultAsync(i => i.Id == request.InvoiceId, cancellationToken);
        if (invoice is null)
        {
            return Error.NotFound("INV-1", "Errors.SalesInvoices.NotFound");
        }

        if (!await branches.CanAccessAsync(invoice.BranchId, cancellationToken))
        {
            return Error.Forbidden("BRN-3", "Errors.Branches.NoAccess");
        }

        if (!invoice.Status.IsOpen() || invoice.Balance.Amount <= 0)
        {
            return Error.BusinessRule("OPY-2", "Errors.OnlinePayments.InvoiceNotPayable");
        }

        var gateway = await db.Set<PaymentGateway>().AsNoTracking().SingleOrDefaultAsync(g => g.Code == request.GatewayCode, cancellationToken);
        var own = gateway is null ? null : await db.Set<ActivityPaymentGateway>().AsNoTracking().SingleOrDefaultAsync(g => g.PaymentGatewayId == gateway.Id, cancellationToken);
        if (gateway is null || own is null || !own.IsActive)
        {
            return Error.BusinessRule("OPY-1", "Errors.OnlinePayments.GatewayNotActive"); // OPY-1: needs an active gateway of this Activity
        }

        // B-35: the customer is only sent back to a host this business named, over https.
        if (!own.AllowsReturnTo(request.SuccessUrl) || !own.AllowsReturnTo(request.CancelUrl))
        {
            return Error.BusinessRule("OPY-2", "Errors.OnlinePayments.ReturnHostNotAllowed");
        }

        var currency = await db.Set<Activity>().AsNoTracking().Where(a => a.Id == tenant.ActivityId).Select(a => a.CurrencyCode).SingleAsync(cancellationToken);
        var now = clock.UtcNow.UtcDateTime;
        var reference = "BMP-" + Guid.NewGuid().ToString("N");
        var transaction = OnlinePaymentTransaction.Initiate(
            own.Id, gateway.Id, invoice.Id, invoice.Balance, currency, reference, now.AddHours(OnlinePaymentRules.PendingExpiryHours));
        db.Set<OnlinePaymentTransaction>().Add(transaction);

        var credentials = new ProviderCredentials(own.Mode, protector.Unprotect(tenant.ActivityId, own.SecretKeyProtected), own.PublishableKey);
        CheckoutSession session;
        try
        {
            session = await providers.Get(gateway.Code).CreateCheckoutAsync(
                new CheckoutRequest(credentials, reference, invoice.Balance.Amount, currency, $"Invoice {invoice.DisplayNumber}", WithReference(request.SuccessUrl, reference), WithReference(request.CancelUrl, reference)), cancellationToken);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException)
        {
            return Error.BusinessRule("OPY-2", "Errors.OnlinePayments.ProviderUnavailable"); // nothing is saved; the customer can try again
        }

        transaction.MarkPending(session.SessionId);
        audit.Record("OnlinePayment.Initiated", nameof(OnlinePaymentTransaction), transaction.Id.ToString(), newValues: new { reference, Amount = invoice.Balance.Amount, currency });
        await db.SaveChangesAsync(cancellationToken);
        return new InitiatedOnlinePayment(transaction.Id, reference, session.RedirectUrl);
    }

    /// <summary>The page the customer returns to learns which payment it is about from the reference in its address (informational only, OPY-2).</summary>
    private static Uri WithReference(Uri url, string reference)
    {
        var builder = new UriBuilder(url);
        var query = string.IsNullOrEmpty(builder.Query) ? string.Empty : builder.Query.TrimStart('?') + "&";
        builder.Query = query + "ref=" + Uri.EscapeDataString(reference);
        return builder.Uri;
    }
}

[RequiresPermission(Permissions.OnlinePayments.View)]
[RequiresModule(ModuleCodes.OnlinePayments)]
public sealed class GetOnlinePaymentHandler(IAppDbContext db) : IHandler<GetOnlinePaymentQuery, Result<OnlinePaymentView>>
{
    public async Task<Result<OnlinePaymentView>> HandleAsync(GetOnlinePaymentQuery request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var reference = request.Reference;
        var transaction = await db.Set<OnlinePaymentTransaction>().AsNoTracking().SingleOrDefaultAsync(t => t.Reference == reference, cancellationToken);
        return transaction is null ? Error.NotFound("OPY-2", "Errors.OnlinePayments.NotFound") : await OnlinePaymentViews.BuildAsync(db, transaction, cancellationToken);
    }
}

[RequiresPermission(Permissions.OnlinePayments.Initiate)]
[RequiresModule(ModuleCodes.OnlinePayments)]
public sealed class RefreshOnlinePaymentHandler(IAppDbContext db, OnlinePaymentSync sync, IAuditWriter audit) : IHandler<RefreshOnlinePaymentCommand, Result<OnlinePaymentView>>
{
    public async Task<Result<OnlinePaymentView>> HandleAsync(RefreshOnlinePaymentCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var transaction = await db.Set<OnlinePaymentTransaction>().SingleOrDefaultAsync(t => t.Id == request.TransactionId, cancellationToken);
        if (transaction is null)
        {
            return Error.NotFound("OPY-2", "Errors.OnlinePayments.NotFound");
        }

        ApplyResult result;
        try
        {
            result = await sync.SyncAsync(transaction, expireWhenPending: false, cancellationToken);
            if (result.Outcome == ApplyOutcome.Mismatch)
            {
                return Error.BusinessRule("OPY-3", "Errors.OnlinePayments.Mismatch");
            }

            audit.Record("OnlinePayment.Refreshed", nameof(OnlinePaymentTransaction), transaction.Id.ToString(), newValues: new { Result = result.Outcome.ToString(), Status = transaction.Status.ToString() });
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return Error.BusinessRule("OPY-2", "Errors.OnlinePayments.ProviderUnavailable");
        }
        catch (DbUpdateConcurrencyException)
        {
            return Error.Concurrency("Errors.OnlinePayments.Changed");
        }

        return await OnlinePaymentViews.BuildAsync(db, transaction, cancellationToken);
    }
}

internal static class OnlinePaymentViews
{
    public static async Task<OnlinePaymentView> BuildAsync(IAppDbContext db, OnlinePaymentTransaction t, CancellationToken cancellationToken)
    {
        var number = await db.Set<SalesInvoice>().AsNoTracking().Where(i => i.Id == t.InvoiceId).Select(i => i.DisplayNumber).SingleOrDefaultAsync(cancellationToken);
        return new OnlinePaymentView(t.Id, t.Reference, t.Status, t.Amount.Amount, t.CurrencyCode, t.InvoiceId, number, t.PaymentId, t.ExpiresAtUtc);
    }
}

// ---- Online refund (OPY-8) ----------------------------------------------------------------------------------------

/// <summary>Refunds through the provider. The local refund payment is made only after the provider confirms it.</summary>
public sealed record RefundOnlinePaymentCommand(Guid TransactionId, decimal Amount, string? Reason) : ICommand<Result<OnlineRefundOutcome>>;

public sealed record OnlineRefundOutcome(OnlineRefundStatus Status, Guid? RefundPaymentId);

[RequiresPermission(Permissions.OnlinePayments.Refund)]
[RequiresModule(ModuleCodes.OnlinePayments)]
public sealed class RefundOnlinePaymentHandler(
    IAppDbContext db, ITenantContext tenant, IClock clock, IBranchAccess branches, IDocumentNumbers numbers, IPaymentProviderFactory providers, ISecretProtector protector, IAuditWriter audit)
    : IHandler<RefundOnlinePaymentCommand, Result<OnlineRefundOutcome>>
{
    public async Task<Result<OnlineRefundOutcome>> HandleAsync(RefundOnlinePaymentCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var transaction = await db.Set<OnlinePaymentTransaction>().SingleOrDefaultAsync(t => t.Id == request.TransactionId, cancellationToken);
        if (transaction is null)
        {
            return Error.NotFound("OPY-2", "Errors.OnlinePayments.NotFound");
        }

        if (transaction.Status != OnlinePaymentStatus.Succeeded || transaction.PaymentId is not { } paymentId || transaction.ProviderTransactionId is null)
        {
            return Error.BusinessRule("OPY-8", "Errors.OnlinePayments.NotRefundable");
        }

        var payment = await db.Set<Payment>().SingleAsync(p => p.Id == paymentId, cancellationToken);
        if (!await branches.CanAccessAsync(payment.BranchId, cancellationToken))
        {
            return Error.Forbidden("BRN-3", "Errors.Branches.NoAccess");
        }

        var amount = Money.Of(request.Amount);
        if (string.IsNullOrWhiteSpace(request.Reason))
        {
            return Error.Validation("OPY-8", "Errors.Validation", new Dictionary<string, string[]> { ["Reason"] = ["Errors.Payments.ReasonRequired"] });
        }

        if (amount.Amount <= 0 || amount > payment.Amount - payment.RefundedAmount)
        {
            return Error.BusinessRule("OPY-8", "Errors.Payments.ExceedsRefundable");
        }

        var gateway = await db.Set<PaymentGateway>().AsNoTracking().SingleAsync(g => g.Id == transaction.PaymentGatewayId, cancellationToken);
        if (!gateway.SupportsRefund)
        {
            return Error.BusinessRule("OPY-8", "Errors.OnlinePayments.NotRefundable");
        }

        var own = await db.Set<ActivityPaymentGateway>().AsNoTracking().SingleAsync(g => g.Id == transaction.ActivityPaymentGatewayId, cancellationToken);
        var account = await db.Set<FinancialAccount>().SingleAsync(a => a.Id == own.FinancialAccountId, cancellationToken);
        var refund = OnlineRefund.Request(transaction.Id, amount, request.Reason);
        db.Set<OnlineRefund>().Add(refund);

        // OPY-8: the provider goes first. Nothing local is refunded until it says the money went back.
        ProviderRefundResult result;
        try
        {
            result = await providers.Get(gateway.Code).RefundAsync(
                new ProviderRefundRequest(
                    new ProviderCredentials(own.Mode, protector.Unprotect(tenant.ActivityId, own.SecretKeyProtected), own.PublishableKey),
                    transaction.ProviderTransactionId, amount.Amount, request.Reason.Trim(), transaction.Reference),
                cancellationToken);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return Error.BusinessRule("OPY-2", "Errors.OnlinePayments.ProviderUnavailable");
        }

        if (result.State == ProviderRefundState.Failed)
        {
            refund.Fail(result.ProviderRefundId);
            audit.Record("OnlineRefund.Failed", nameof(OnlinePaymentTransaction), transaction.Id.ToString(), reason: request.Reason);
            await db.SaveChangesAsync(cancellationToken);
            return new OnlineRefundOutcome(OnlineRefundStatus.Failed, null);
        }

        if (result.State == ProviderRefundState.Pending)
        {
            audit.Record("OnlineRefund.Requested", nameof(OnlinePaymentTransaction), transaction.Id.ToString(), reason: request.Reason);
            await db.SaveChangesAsync(cancellationToken);
            return new OnlineRefundOutcome(OnlineRefundStatus.Requested, null);
        }

        var local = await PaymentReversalSupport.RefundAsync(
            db, clock, tenant, numbers, audit, payment, account, PaymentMethodKind.Online, amount, request.Reason, null, cancellationToken);
        if (local.IsFailure)
        {
            return local.Error;
        }

        refund.Succeed(result.ProviderRefundId, local.Value.Id);
        if (payment.RefundedAmount == payment.Amount)
        {
            transaction.MarkRefunded();
        }

        audit.Record("OnlineRefund.Succeeded", nameof(OnlinePaymentTransaction), transaction.Id.ToString(), reason: request.Reason);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Error.Concurrency("Errors.OnlinePayments.Changed");
        }

        return new OnlineRefundOutcome(OnlineRefundStatus.Succeeded, local.Value.Id);
    }
}
