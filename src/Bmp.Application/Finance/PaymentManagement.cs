using Bmp.Application.Abstractions;
using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Authorization;
using Bmp.Application.Inventory;
using Bmp.Application.Purchasing;
using Bmp.Application.Querying;
using Bmp.Domain.Common;
using Bmp.Domain.Core;
using Bmp.Domain.Finance;
using Bmp.Domain.Numbering;
using Bmp.Domain.Purchasing;
using Bmp.Domain.Sales;
using Microsoft.EntityFrameworkCore;

namespace Bmp.Application.Finance;

/// <summary>One slice of a payment set against one invoice (PAY-6).</summary>
public sealed record AllocationInput(Guid InvoiceId, decimal Amount);

/// <summary>PAY-1, PAY-5: money in from a customer. Cash, bank and card are successful at once, a cheque stays pending until it clears. Optional allocations settle invoices in the same step.</summary>
public sealed record ReceivePaymentCommand(
    Guid CustomerId, Guid BranchId, Guid FinancialAccountId, PaymentMethodKind Method, decimal Amount, DateOnly? PaymentDate, string? Reference, string? ChequeNumber,
    DateOnly? ChequeDueDate, string? Notes, IReadOnlyList<AllocationInput>? Allocations) : ICommand<Result<Guid>>;

/// <summary>PAY-1: money out to a supplier. Same shape as a receipt.</summary>
public sealed record DisbursePaymentCommand(
    Guid SupplierId, Guid BranchId, Guid FinancialAccountId, PaymentMethodKind Method, decimal Amount, DateOnly? PaymentDate, string? Reference, string? ChequeNumber,
    DateOnly? ChequeDueDate, string? Notes, IReadOnlyList<AllocationInput>? Allocations) : ICommand<Result<Guid>>;

/// <summary>PAY-6: sets part of an existing payment against an invoice. Over-payment stays unallocated until this is used.</summary>
public sealed record AllocatePaymentCommand(Guid PaymentId, Guid InvoiceId, decimal Amount) : ICommand<Result>;

/// <summary>PAY-5: the cheque cleared (or bounced). Clearing posts the money to the account.</summary>
public sealed record ClearChequeCommand(Guid PaymentId, bool Cleared, DateOnly? ClearedOn) : ICommand<Result>;

public sealed record ListPaymentsQuery(PaymentPartyType? PartyType = null, Guid? PartyId = null, bool OnlyUnallocated = false, PageRequest? Page = null) : IQuery<Result<IReadOnlyList<PaymentSummary>>>;

public sealed record GetPaymentQuery(Guid Id) : IQuery<Result<PaymentView>>;

public sealed record PaymentSummary(
    Guid Id, string DisplayNumber, PaymentType PaymentType, PaymentMethodKind MethodKind, PaymentPartyType PartyType, Guid PartyId, string PartyName, PaymentStatus Status,
    DateOnly PaymentDate, decimal Amount, decimal AllocatedAmount, decimal Unallocated);

public sealed record PaymentView(
    Guid Id, string DisplayNumber, PaymentType PaymentType, PaymentMethodKind MethodKind, PaymentPartyType PartyType, Guid PartyId, string PartyName, Guid BranchId,
    Guid? FinancialAccountId, PaymentStatus Status, DateOnly PaymentDate, decimal Amount, decimal AllocatedAmount, decimal RefundedAmount, decimal Unallocated,
    string? Reference, string? ChequeNumber, DateOnly? ChequeDueDate, string? Notes, Guid? RefundOfPaymentId, string? Reason, IReadOnlyList<PaymentAllocationView> Allocations);

public sealed record PaymentAllocationView(Guid Id, AllocationTarget TargetType, Guid InvoiceId, string? InvoiceNumber, decimal Amount, DateTime AllocatedAtUtc);

internal sealed record NewPayment(
    PaymentType Type, PaymentPartyType PartyType, Guid PartyId, Guid BranchId, Guid AccountId, PaymentMethodKind Method, decimal Amount, DateOnly? Date,
    string? Reference, string? ChequeNumber, DateOnly? ChequeDueDate, string? Notes, IReadOnlyList<AllocationInput>? Allocations);

internal static class PaymentSupport
{
    public static async Task<Result<Guid>> CreateAsync(
        IAppDbContext db, IClock clock, ITenantContext tenant, IBranchAccess branches, IDocumentNumbers numbers, IAuditWriter audit,
        NewPayment request, CancellationToken cancellationToken)
    {
        if (!await branches.CanAccessAsync(request.BranchId, cancellationToken))
        {
            return Error.Forbidden("BRN-3", "Errors.Branches.NoAccess");
        }

        var partyId = request.PartyId;
        var partyExists = request.PartyType == PaymentPartyType.Customer
            ? await db.Set<Customer>().AnyAsync(c => c.Id == partyId, cancellationToken)
            : await db.Set<Supplier>().AnyAsync(s => s.Id == partyId, cancellationToken);
        if (!partyExists)
        {
            return request.PartyType == PaymentPartyType.Customer
                ? Error.NotFound("MST-1", "Errors.Customers.NotFound")
                : Error.NotFound("MST-1", "Errors.Suppliers.NotFound");
        }

        var account = await db.Set<FinancialAccount>().SingleOrDefaultAsync(a => a.Id == request.AccountId, cancellationToken);
        if (account is null)
        {
            return Error.NotFound("PAY-2", "Errors.Accounts.NotFound");
        }

        // PAY-2: right kind of account for the method, active, and of this branch (or open to all).
        if (!account.IsActive || !account.Accepts(request.Method) || (account.BranchId is { } accountBranch && accountBranch != request.BranchId))
        {
            return Error.BusinessRule("PAY-2", "Errors.Payments.AccountNotAllowed");
        }

        var today = await InventorySupport.TodayAsync(db, tenant, clock, cancellationToken);
        var display = await numbers.NextAsync(DocumentType.Payment, request.BranchId, cancellationToken: cancellationToken);
        var payment = Payment.Create(
            request.Type, request.Method, request.PartyType, request.PartyId, request.BranchId, request.AccountId, Money.Of(request.Amount), request.Date ?? today, today,
            request.Reference, request.ChequeNumber, request.ChequeDueDate, request.Notes, PurchaseInvoiceSupport.CounterOf(display), display);
        if (payment.IsFailure)
        {
            return payment.Error;
        }

        db.Set<Payment>().Add(payment.Value);

        // PAY-4: only a successful payment moves the account; a cheque posts when it clears.
        if (payment.Value.Status == PaymentStatus.Successful)
        {
            PostToAccount(db, account, payment.Value, payment.Value.PaymentDate);
        }

        var now = clock.UtcNow.UtcDateTime;
        foreach (var slice in request.Allocations ?? [])
        {
            var allocated = await AllocateAsync(db, payment.Value, slice.InvoiceId, Money.Of(slice.Amount), now, cancellationToken);
            if (allocated.IsFailure)
            {
                return allocated.Error;
            }
        }

        audit.Record(
            "Payment.Created", nameof(Payment), payment.Value.Id.ToString(),
            newValues: new { display, request.Type, request.Method, request.Amount, Allocated = payment.Value.AllocatedAmount.Amount, Status = payment.Value.Status.ToString() });
        return await SaveAsync(db, () => payment.Value.Id, cancellationToken);
    }

    /// <summary>
    /// PAY-6, INV-10: moves part of the payment onto an invoice. The payment and the invoice both change, so two allocations of
    /// the same money, or two payments against the same invoice, meet at a row version; the CHECK constraints hold the same lines.
    /// </summary>
    public static async Task<Result> AllocateAsync(IAppDbContext db, Payment payment, Guid invoiceId, Money amount, DateTime utcNow, CancellationToken cancellationToken)
    {
        PaymentAllocation? allocation;
        if (payment.PartyType == PaymentPartyType.Customer)
        {
            var invoice = await db.Set<SalesInvoice>().SingleOrDefaultAsync(i => i.Id == invoiceId, cancellationToken);
            if (invoice is null)
            {
                return Error.NotFound("INV-1", "Errors.SalesInvoices.NotFound");
            }

            if (invoice.CustomerId != payment.CustomerId)
            {
                return Error.BusinessRule("PAY-6", "Errors.Payments.PartyMismatch");
            }

            var applied = invoice.ApplyPayment(amount);
            if (applied.IsFailure)
            {
                return applied;
            }

            var made = payment.Allocate(AllocationTarget.SalesInvoice, invoice.Id, amount, utcNow);
            if (made.IsFailure)
            {
                return made.Error;
            }

            allocation = made.Value;
        }
        else
        {
            var invoice = await db.Set<PurchaseInvoice>().SingleOrDefaultAsync(i => i.Id == invoiceId, cancellationToken);
            if (invoice is null)
            {
                return Error.NotFound("PUR-1", "Errors.PurchaseInvoices.NotFound");
            }

            if (invoice.SupplierId != payment.SupplierId)
            {
                return Error.BusinessRule("PAY-6", "Errors.Payments.PartyMismatch");
            }

            var applied = invoice.ApplyPayment(amount);
            if (applied.IsFailure)
            {
                return applied;
            }

            var made = payment.Allocate(AllocationTarget.PurchaseInvoice, invoice.Id, amount, utcNow);
            if (made.IsFailure)
            {
                return made.Error;
            }

            allocation = made.Value;
        }

        db.Set<PaymentAllocation>().Add(allocation);
        return Result.Success();
    }

    /// <summary>PAY-2, PAY-4: a receipt adds to the account, a disbursement takes from it.</summary>
    public static void PostToAccount(IAppDbContext db, FinancialAccount account, Payment payment, DateOnly date)
    {
        var direction = payment.PaymentType == PaymentType.Receipt ? AccountDirection.In : AccountDirection.Out;
        db.Set<AccountTransaction>().Add(account.Post(direction, payment.Amount, AccountSourceType.Payment, payment.Id, date));
    }

    public static async Task<Result<T>> SaveAsync<T>(IAppDbContext db, Func<T> result, CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Error.Concurrency("Errors.Payments.Changed");
        }

        return result();
    }
}

[RequiresPermission(Permissions.Payments.Receive)]
[RequiresModule(ModuleCodes.Payments)]
public sealed class ReceivePaymentHandler(
    IAppDbContext db, IClock clock, ITenantContext tenant, IBranchAccess branches, IDocumentNumbers numbers, IAuditWriter audit)
    : IHandler<ReceivePaymentCommand, Result<Guid>>
{
    public Task<Result<Guid>> HandleAsync(ReceivePaymentCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        return PaymentSupport.CreateAsync(
            db, clock, tenant, branches, numbers, audit,
            new NewPayment(
                PaymentType.Receipt, PaymentPartyType.Customer, request.CustomerId, request.BranchId, request.FinancialAccountId, request.Method, request.Amount,
                request.PaymentDate, request.Reference, request.ChequeNumber, request.ChequeDueDate, request.Notes, request.Allocations),
            cancellationToken);
    }
}

[RequiresPermission(Permissions.Payments.Disburse)]
[RequiresModule(ModuleCodes.Payments)]
public sealed class DisbursePaymentHandler(
    IAppDbContext db, IClock clock, ITenantContext tenant, IBranchAccess branches, IDocumentNumbers numbers, IAuditWriter audit)
    : IHandler<DisbursePaymentCommand, Result<Guid>>
{
    public Task<Result<Guid>> HandleAsync(DisbursePaymentCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        return PaymentSupport.CreateAsync(
            db, clock, tenant, branches, numbers, audit,
            new NewPayment(
                PaymentType.Disbursement, PaymentPartyType.Supplier, request.SupplierId, request.BranchId, request.FinancialAccountId, request.Method, request.Amount,
                request.PaymentDate, request.Reference, request.ChequeNumber, request.ChequeDueDate, request.Notes, request.Allocations),
            cancellationToken);
    }
}

[RequiresPermission(Permissions.Payments.Allocate)]
[RequiresModule(ModuleCodes.Payments)]
public sealed class AllocatePaymentHandler(IAppDbContext db, IClock clock, IBranchAccess branches, IAuditWriter audit) : IHandler<AllocatePaymentCommand, Result>
{
    public async Task<Result> HandleAsync(AllocatePaymentCommand request, CancellationToken cancellationToken = default)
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

        var allocated = await PaymentSupport.AllocateAsync(db, payment, request.InvoiceId, Money.Of(request.Amount), clock.UtcNow.UtcDateTime, cancellationToken);
        if (allocated.IsFailure)
        {
            return allocated;
        }

        audit.Record("Payment.Allocated", nameof(Payment), payment.Id.ToString(), newValues: new { request.InvoiceId, request.Amount, Allocated = payment.AllocatedAmount.Amount });
        var saved = await PaymentSupport.SaveAsync(db, () => true, cancellationToken);
        return saved.IsFailure ? saved.Error : Result.Success();
    }
}

[RequiresPermission(Permissions.Payments.Allocate)]
[RequiresModule(ModuleCodes.Payments)]
public sealed class ClearChequeHandler(IAppDbContext db, IClock clock, ITenantContext tenant, IBranchAccess branches, IAuditWriter audit) : IHandler<ClearChequeCommand, Result>
{
    public async Task<Result> HandleAsync(ClearChequeCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var payment = await db.Set<Payment>().SingleOrDefaultAsync(p => p.Id == request.PaymentId, cancellationToken);
        if (payment is null || payment.MethodKind != PaymentMethodKind.Cheque)
        {
            return Error.NotFound("PAY-1", "Errors.Payments.NotFound");
        }

        if (!await branches.CanAccessAsync(payment.BranchId, cancellationToken))
        {
            return Error.Forbidden("BRN-3", "Errors.Branches.NoAccess");
        }

        if (request.Cleared)
        {
            var cleared = payment.Clear();
            if (cleared.IsFailure)
            {
                return cleared;
            }

            var account = await db.Set<FinancialAccount>().SingleAsync(a => a.Id == payment.FinancialAccountId, cancellationToken);
            var date = request.ClearedOn ?? await InventorySupport.TodayAsync(db, tenant, clock, cancellationToken);
            PaymentSupport.PostToAccount(db, account, payment, date);
        }
        else
        {
            var failed = payment.Fail(cancelled: false);
            if (failed.IsFailure)
            {
                return failed;
            }
        }

        audit.Record(request.Cleared ? "Payment.ChequeCleared" : "Payment.ChequeBounced", nameof(Payment), payment.Id.ToString());
        var saved = await PaymentSupport.SaveAsync(db, () => true, cancellationToken);
        return saved.IsFailure ? saved.Error : Result.Success();
    }
}

[RequiresPermission(Permissions.Payments.View)]
[RequiresModule(ModuleCodes.Payments)]
public sealed class ListPaymentsHandler(IAppDbContext db) : IHandler<ListPaymentsQuery, Result<IReadOnlyList<PaymentSummary>>>
{
    public async Task<Result<IReadOnlyList<PaymentSummary>>> HandleAsync(ListPaymentsQuery request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var partyType = request.PartyType;
        var partyId = request.PartyId;
        var onlyUnallocated = request.OnlyUnallocated;
        var rows = await db.Set<Payment>().AsNoTracking()
            .Where(p => (partyType == null || p.PartyType == partyType)
                && (partyId == null || p.CustomerId == partyId || p.SupplierId == partyId)
                && (!onlyUnallocated || (p.RefundOfPaymentId == null && p.Amount > p.AllocatedAmount + p.RefundedAmount && (p.Status == PaymentStatus.Successful || p.Status == PaymentStatus.PartiallyRefunded))))
            .OrderByDescending(p => p.Number).ThenByDescending(p => p.Id)
            .SliceAsync(request.Page, cancellationToken);
        var names = await PartyNamesAsync(db, rows.Rows.Select(p => p.PartyId).Distinct().ToList(), cancellationToken);
        return Result.Success(rows.Map(p => new PaymentSummary(
            p.Id, p.DisplayNumber, p.PaymentType, p.MethodKind, p.PartyType, p.PartyId, names.GetValueOrDefault(p.PartyId, string.Empty), p.Status, p.PaymentDate,
            p.Amount.Amount, p.AllocatedAmount.Amount, p.Unallocated.Amount)));
    }

    /// <summary>Only the parties named by one page of payments (B-19), not every customer and supplier of the business.</summary>
    internal static async Task<Dictionary<Guid, string>> PartyNamesAsync(IAppDbContext db, List<Guid> ids, CancellationToken cancellationToken)
    {
        var names = await db.Set<Customer>().AsNoTracking().Where(c => ids.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.Name, cancellationToken);
        foreach (var supplier in await db.Set<Supplier>().AsNoTracking().Where(s => ids.Contains(s.Id)).Select(s => new { s.Id, s.Name }).ToListAsync(cancellationToken))
        {
            names[supplier.Id] = supplier.Name;
        }

        return names;
    }

    internal static async Task<Dictionary<Guid, string>> PartyNamesAsync(IAppDbContext db, CancellationToken cancellationToken)
    {
        var names = await db.Set<Customer>().AsNoTracking().ToDictionaryAsync(c => c.Id, c => c.Name, cancellationToken);
        foreach (var supplier in await db.Set<Supplier>().AsNoTracking().Select(s => new { s.Id, s.Name }).ToListAsync(cancellationToken))
        {
            names[supplier.Id] = supplier.Name;
        }

        return names;
    }
}

[RequiresPermission(Permissions.Payments.View)]
[RequiresModule(ModuleCodes.Payments)]
public sealed class GetPaymentHandler(IAppDbContext db) : IHandler<GetPaymentQuery, Result<PaymentView>>
{
    public async Task<Result<PaymentView>> HandleAsync(GetPaymentQuery request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var p = await db.Set<Payment>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == request.Id, cancellationToken);
        if (p is null)
        {
            return Error.NotFound("PAY-1", "Errors.Payments.NotFound");
        }

        var names = await ListPaymentsHandler.PartyNamesAsync(db, cancellationToken);
        var salesNumbers = await db.Set<SalesInvoice>().AsNoTracking().Where(i => i.DisplayNumber != null).ToDictionaryAsync(i => i.Id, i => i.DisplayNumber!, cancellationToken);
        var purchaseNumbers = await db.Set<PurchaseInvoice>().AsNoTracking().Where(i => i.DisplayNumber != null).ToDictionaryAsync(i => i.Id, i => i.DisplayNumber!, cancellationToken);
        var allocations = await db.Set<PaymentAllocation>().AsNoTracking().Where(a => a.PaymentId == p.Id).OrderBy(a => a.AllocatedAtUtc).ToListAsync(cancellationToken);
        return new PaymentView(
            p.Id, p.DisplayNumber, p.PaymentType, p.MethodKind, p.PartyType, p.PartyId, names.GetValueOrDefault(p.PartyId, string.Empty), p.BranchId, p.FinancialAccountId,
            p.Status, p.PaymentDate, p.Amount.Amount, p.AllocatedAmount.Amount, p.RefundedAmount.Amount, p.Unallocated.Amount, p.Reference, p.ChequeNumber, p.ChequeDueDate,
            p.Notes, p.RefundOfPaymentId, p.Reason,
            [.. allocations.Select(a =>
            {
                var invoiceId = (a.SalesInvoiceId ?? a.PurchaseInvoiceId)!.Value;
                var number = a.TargetType == AllocationTarget.SalesInvoice ? salesNumbers.GetValueOrDefault(invoiceId) : purchaseNumbers.GetValueOrDefault(invoiceId);
                return new PaymentAllocationView(a.Id, a.TargetType, invoiceId, number, a.Amount.Amount, a.AllocatedAtUtc);
            })]);
    }
}
