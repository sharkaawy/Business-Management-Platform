using Bmp.Application.Abstractions;
using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Authorization;
using Bmp.Application.Inventory;
using Bmp.Application.Purchasing;
using Bmp.Domain.Common;
using Bmp.Domain.Finance;
using Bmp.Domain.Numbering;
using Bmp.Domain.Purchasing;
using Bmp.Domain.Sales;
using Microsoft.EntityFrameworkCore;

namespace Bmp.Application.Finance;

/// <summary>
/// PAY-8: takes money back from a payment. A refund is its own payment in the opposite direction, linked to the original. It
/// comes out of what is not allocated; when more is asked, the newest allocations are reversed first and the invoices owe again.
/// </summary>
public sealed record RefundPaymentCommand(Guid PaymentId, decimal Amount, string? Reason, Guid FinancialAccountId, PaymentMethodKind Method, DateOnly? PaymentDate)
    : ICommand<Result<Guid>>;

/// <summary>PAY-7: a wrong payment is reversed in full with a reason. Its allocations are undone and the account is given back what it took.</summary>
public sealed record VoidPaymentCommand(Guid PaymentId, string? Reason) : ICommand<Result>;

internal static class PaymentReversalSupport
{
    /// <summary>
    /// Frees <paramref name="needed"/> of the payment's allocations, newest first. A reversal undoes a whole allocation (append-only,
    /// one reversal each); when it freed more than needed, the difference is allocated again as a new entry.
    /// </summary>
    public static async Task<Result> FreeAsync(IAppDbContext db, Payment payment, Money needed, DateTime utcNow, CancellationToken cancellationToken)
    {
        if (needed.Amount <= 0)
        {
            return Result.Success();
        }

        var all = await db.Set<PaymentAllocation>().Where(a => a.PaymentId == payment.Id).ToListAsync(cancellationToken);
        var reversed = all.Where(a => a.ReversalOfAllocationId != null).Select(a => a.ReversalOfAllocationId!.Value).ToHashSet();
        var active = all.Where(a => a.Amount.Amount > 0 && !reversed.Contains(a.Id)).OrderByDescending(a => a.AllocatedAtUtc).ThenByDescending(a => a.CreatedAtUtc).ToList();

        var remaining = needed;
        foreach (var allocation in active)
        {
            if (remaining.Amount <= 0)
            {
                break;
            }

            var gave = await GiveBackAsync(db, allocation, cancellationToken);
            if (gave.IsFailure)
            {
                return gave;
            }

            db.Set<PaymentAllocation>().Add(payment.ReverseAllocation(allocation, utcNow));
            if (allocation.Amount > remaining)
            {
                var keep = allocation.Amount - remaining;
                var again = await PaymentSupport.AllocateAsync(db, payment, (allocation.SalesInvoiceId ?? allocation.PurchaseInvoiceId)!.Value, keep, utcNow, cancellationToken);
                if (again.IsFailure)
                {
                    return again;
                }

                remaining = Money.Zero;
            }
            else
            {
                remaining -= allocation.Amount;
            }
        }

        return remaining.Amount > 0 ? Error.BusinessRule("PAY-8", "Errors.Payments.ExceedsRefundable") : Result.Success();
    }

    /// <summary>
    /// PAY-8: the refund itself, shared by the staff refund and the online refund (OPY-8). Frees what is allocated if needed, registers the
    /// refund on the payment, makes the opposite payment and moves the account. Does not save.
    /// </summary>
    public static async Task<Result<Payment>> RefundAsync(
        IAppDbContext db, IClock clock, ITenantContext tenant, IDocumentNumbers numbers, IAuditWriter audit, Payment payment, FinancialAccount account,
        PaymentMethodKind method, Money amount, string? reason, DateOnly? date, CancellationToken cancellationToken)
    {
        var freed = await FreeAsync(db, payment, Money.Max(amount - payment.Unallocated, Money.Zero), clock.UtcNow.UtcDateTime, cancellationToken);
        if (freed.IsFailure)
        {
            return freed.Error;
        }

        var refunded = payment.Refund(amount, reason);
        if (refunded.IsFailure)
        {
            return refunded.Error;
        }

        var today = await InventorySupport.TodayAsync(db, tenant, clock, cancellationToken);
        var display = await numbers.NextAsync(DocumentType.Payment, payment.BranchId, cancellationToken: cancellationToken);
        var refund = payment.CreateRefundPayment(amount, method, account.Id, date ?? today, today, reason, PurchaseInvoiceSupport.CounterOf(display), display);
        if (refund.IsFailure)
        {
            return refund.Error;
        }

        db.Set<Payment>().Add(refund.Value);
        PaymentSupport.PostToAccount(db, account, refund.Value, refund.Value.PaymentDate);
        audit.Record(
            "Payment.Refunded", nameof(Payment), payment.Id.ToString(),
            newValues: new { Refund = display, Amount = amount.Amount, Status = payment.Status.ToString() }, reason: reason);
        return refund.Value;
    }

    private static async Task<Result> GiveBackAsync(IAppDbContext db, PaymentAllocation allocation, CancellationToken cancellationToken)
    {
        if (allocation.TargetType == AllocationTarget.SalesInvoice)
        {
            var invoice = await db.Set<SalesInvoice>().SingleOrDefaultAsync(i => i.Id == allocation.SalesInvoiceId, cancellationToken);
            return invoice is null ? Error.NotFound("INV-1", "Errors.SalesInvoices.NotFound") : invoice.ReversePayment(allocation.Amount);
        }

        var purchase = await db.Set<PurchaseInvoice>().SingleOrDefaultAsync(i => i.Id == allocation.PurchaseInvoiceId, cancellationToken);
        return purchase is null ? Error.NotFound("PUR-1", "Errors.PurchaseInvoices.NotFound") : purchase.ReversePayment(allocation.Amount);
    }
}

[RequiresPermission(Permissions.Payments.Refund)]
[RequiresModule(ModuleCodes.Payments)]
public sealed class RefundPaymentHandler(IAppDbContext db, IClock clock, ITenantContext tenant, IBranchAccess branches, IDocumentNumbers numbers, IAuditWriter audit)
    : IHandler<RefundPaymentCommand, Result<Guid>>
{
    public async Task<Result<Guid>> HandleAsync(RefundPaymentCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var payment = await db.Set<Payment>().SingleOrDefaultAsync(p => p.Id == request.PaymentId, cancellationToken);
        if (payment is null)
        {
            return Error.NotFound("PAY-1", "Errors.Payments.NotFound");
        }

        if (!await branches.CanAccessAsync(payment.BranchId, cancellationToken))
        {
            return Error.Forbidden("BRN-3", "Errors.Branches.NoAccess");
        }

        var account = await db.Set<FinancialAccount>().SingleOrDefaultAsync(a => a.Id == request.FinancialAccountId, cancellationToken);
        if (account is null)
        {
            return Error.NotFound("PAY-2", "Errors.Accounts.NotFound");
        }

        if (!account.IsActive || !account.Accepts(request.Method) || (account.BranchId is { } accountBranch && accountBranch != payment.BranchId))
        {
            return Error.BusinessRule("PAY-2", "Errors.Payments.AccountNotAllowed");
        }

        var refund = await PaymentReversalSupport.RefundAsync(
            db, clock, tenant, numbers, audit, payment, account, request.Method, Money.Of(request.Amount), request.Reason, request.PaymentDate, cancellationToken);
        if (refund.IsFailure)
        {
            return refund.Error;
        }

        return await PaymentSupport.SaveAsync(db, () => refund.Value.Id, cancellationToken);
    }
}

[RequiresPermission(Permissions.Payments.Void)]
[RequiresModule(ModuleCodes.Payments)]
public sealed class VoidPaymentHandler(IAppDbContext db, IClock clock, ITenantContext tenant, IBranchAccess branches, IAuditWriter audit) : IHandler<VoidPaymentCommand, Result>
{
    public async Task<Result> HandleAsync(VoidPaymentCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var payment = await db.Set<Payment>().SingleOrDefaultAsync(p => p.Id == request.PaymentId, cancellationToken);
        if (payment is null)
        {
            return Error.NotFound("PAY-1", "Errors.Payments.NotFound");
        }

        if (!await branches.CanAccessAsync(payment.BranchId, cancellationToken))
        {
            return Error.Forbidden("BRN-3", "Errors.Branches.NoAccess");
        }

        var freed = await PaymentReversalSupport.FreeAsync(db, payment, payment.AllocatedAmount, clock.UtcNow.UtcDateTime, cancellationToken);
        if (freed.IsFailure)
        {
            return freed;
        }

        var voided = payment.Void(request.Reason);
        if (voided.IsFailure)
        {
            return voided;
        }

        // The account gets back what the payment took (or gave): the opposite movement, in the cash book.
        var account = await db.Set<FinancialAccount>().SingleAsync(a => a.Id == payment.FinancialAccountId, cancellationToken);
        var direction = payment.PaymentType == PaymentType.Receipt ? AccountDirection.Out : AccountDirection.In;
        db.Set<AccountTransaction>().Add(
            account.Post(direction, payment.Amount, AccountSourceType.Payment, payment.Id, await InventorySupport.TodayAsync(db, tenant, clock, cancellationToken)));
        audit.Record("Payment.Voided", nameof(Payment), payment.Id.ToString(), reason: request.Reason);
        var saved = await PaymentSupport.SaveAsync(db, () => true, cancellationToken);
        return saved.IsFailure ? saved.Error : Result.Success();
    }
}
