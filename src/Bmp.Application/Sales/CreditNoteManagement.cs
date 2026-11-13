using Bmp.Application.Abstractions;
using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Authorization;
using Bmp.Application.Inventory;
using Bmp.Application.Purchasing;
using Bmp.Application.Querying;
using Bmp.Domain.Common;
using Bmp.Domain.Core;
using Bmp.Domain.Numbering;
using Bmp.Domain.Sales;
using Bmp.Domain.Taxation;
using Microsoft.EntityFrameworkCore;

namespace Bmp.Application.Sales;

public sealed record ListCreditNotesQuery(Guid? CustomerId = null, Guid? InvoiceId = null, PageRequest? Page = null) : IQuery<Result<IReadOnlyList<CreditNoteSummary>>>;

public sealed record GetCreditNoteQuery(Guid Id) : IQuery<Result<CreditNoteView>>;

public sealed record CreditNoteSummary(
    Guid Id, string DisplayNumber, CreditNoteKind Kind, Guid CustomerId, string CustomerName, Guid SalesInvoiceId, string? InvoiceNumber, DateOnly IssueDate, decimal Total);

public sealed record CreditNoteView(
    Guid Id, string DisplayNumber, CreditNoteKind Kind, Guid CustomerId, string CustomerName, Guid SalesInvoiceId, string? InvoiceNumber, Guid? SalesReturnId,
    DateOnly IssueDate, string? Reason, decimal Subtotal, decimal TaxTotal, decimal Total, decimal CreditApplied, decimal CreditUnapplied, DateTime IssuedAtUtc);

/// <summary>RET-4: a credit note with no goods. The amount is entered the way the invoice's prices were (with or without tax) against one of its lines, which gives the rate; a reason is mandatory.</summary>
public sealed record IssuePriceAdjustmentCommand(Guid InvoiceId, Guid InvoiceItemId, decimal Amount, string? Reason, DateOnly? IssueDate) : ICommand<Result<Guid>>;

public sealed record GetCustomerCreditQuery(Guid CustomerId) : IQuery<Result<CustomerCreditView>>;

public sealed record CustomerCreditView(Guid CustomerId, string CustomerName, decimal Balance, IReadOnlyList<CustomerCreditEntryView> Entries);

public sealed record CustomerCreditEntryView(Guid Id, CustomerCreditEntryType Type, decimal Amount, DateOnly EntryDate, string? CreditNoteNumber, string? InvoiceNumber);

/// <summary>RET-5: settles an invoice's balance, wholly or in part, with the customer's own credit.</summary>
public sealed record ApplyCustomerCreditCommand(Guid InvoiceId, decimal Amount) : ICommand<Result>;

internal static class CreditNoteSupport
{
    /// <summary>RET-6: credit notes have their own gapless sequence. The number is taken last, after everything that can fail.</summary>
    public static async Task<(long Number, string Display)> NextNumberAsync(IDocumentNumbers numbers, Guid branchId, CancellationToken cancellationToken)
    {
        var display = await numbers.NextAsync(DocumentType.CreditNote, branchId, cancellationToken: cancellationToken);
        return (PurchaseInvoiceSupport.CounterOf(display), display);
    }

    /// <summary>The balance of a customer's credit ledger.</summary>
    public static async Task<Money> BalanceAsync(IAppDbContext db, Guid customerId, CancellationToken cancellationToken)
    {
        var entries = await db.Set<CustomerCreditEntry>().AsNoTracking().Where(e => e.CustomerId == customerId).Select(e => new { e.Type, e.Amount }).ToListAsync(cancellationToken);
        return Money.Sum(entries.Select(e => e.Type == CustomerCreditEntryType.Earned ? e.Amount : Money.Zero - e.Amount));
    }
}

[RequiresPermission(Permissions.CreditNotes.View)]
[RequiresModule(ModuleCodes.Sales)]
public sealed class ListCreditNotesHandler(IAppDbContext db) : IHandler<ListCreditNotesQuery, Result<IReadOnlyList<CreditNoteSummary>>>
{
    public async Task<Result<IReadOnlyList<CreditNoteSummary>>> HandleAsync(ListCreditNotesQuery request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var customerId = request.CustomerId;
        var invoiceId = request.InvoiceId;
        var rows = await db.Set<CreditNote>().AsNoTracking()
            .Where(n => (customerId == null || n.CustomerId == customerId) && (invoiceId == null || n.SalesInvoiceId == invoiceId))
            .OrderByDescending(n => n.Number).ThenByDescending(n => n.Id)
            .SliceAsync(n => new { n.Id, n.DisplayNumber, n.Kind, n.CustomerId, n.SalesInvoiceId, n.IssueDate, n.Total }, request.Page, cancellationToken);
        var customerIds = rows.Rows.Select(n => n.CustomerId).Distinct().ToList();
        var invoiceIds = rows.Rows.Select(n => n.SalesInvoiceId).Distinct().ToList();
        var customers = await db.Set<Customer>().AsNoTracking().Where(c => customerIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.Name, cancellationToken);
        var invoices = await db.Set<SalesInvoice>().AsNoTracking().Where(i => invoiceIds.Contains(i.Id)).ToDictionaryAsync(i => i.Id, i => i.DisplayNumber, cancellationToken);
        return Result.Success(rows.Map(n => new CreditNoteSummary(
            n.Id, n.DisplayNumber, n.Kind, n.CustomerId, customers.GetValueOrDefault(n.CustomerId, string.Empty), n.SalesInvoiceId,
            invoices.GetValueOrDefault(n.SalesInvoiceId), n.IssueDate, n.Total.Amount)));
    }
}

[RequiresPermission(Permissions.CreditNotes.View)]
[RequiresModule(ModuleCodes.Sales)]
public sealed class GetCreditNoteHandler(IAppDbContext db) : IHandler<GetCreditNoteQuery, Result<CreditNoteView>>
{
    public async Task<Result<CreditNoteView>> HandleAsync(GetCreditNoteQuery request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var n = await db.Set<CreditNote>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == request.Id, cancellationToken);
        if (n is null)
        {
            return Error.NotFound("RET-4", "Errors.CreditNotes.NotFound");
        }

        var invoice = await db.Set<SalesInvoice>().AsNoTracking().Where(i => i.Id == n.SalesInvoiceId).Select(i => new { i.DisplayNumber, i.CustomerName }).SingleAsync(cancellationToken);
        var customer = invoice.CustomerName ?? await db.Set<Customer>().AsNoTracking().Where(c => c.Id == n.CustomerId).Select(c => c.Name).SingleAsync(cancellationToken);
        return new CreditNoteView(
            n.Id, n.DisplayNumber, n.Kind, n.CustomerId, customer, n.SalesInvoiceId, invoice.DisplayNumber, n.SalesReturnId, n.IssueDate, n.Reason,
            n.Subtotal.Amount, n.TaxTotal.Amount, n.Total.Amount, n.CreditApplied.Amount, n.CreditUnapplied.Amount, n.IssuedAtUtc);
    }
}

[RequiresPermission(Permissions.CreditNotes.Issue)]
[RequiresModule(ModuleCodes.Sales)]
public sealed class IssuePriceAdjustmentHandler(
    IAppDbContext db, ICurrentUser user, IClock clock, ITenantContext tenant, IBranchAccess branches, IDocumentNumbers numbers, IAuditWriter audit)
    : IHandler<IssuePriceAdjustmentCommand, Result<Guid>>
{
    public async Task<Result<Guid>> HandleAsync(IssuePriceAdjustmentCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var invoice = await db.Set<SalesInvoice>().Include(i => i.Items).SingleOrDefaultAsync(i => i.Id == request.InvoiceId, cancellationToken);
        if (invoice is null)
        {
            return Error.NotFound("INV-1", "Errors.SalesInvoices.NotFound");
        }

        if (!invoice.Status.IsLive())
        {
            return Error.BusinessRule("RET-1", "Errors.SalesReturns.InvoiceNotIssued");
        }

        if (!await branches.CanAccessAsync(invoice.BranchId, cancellationToken))
        {
            return Error.Forbidden("BRN-3", "Errors.Branches.NoAccess");
        }

        if (string.IsNullOrWhiteSpace(request.Reason))
        {
            return Error.Validation("RET-4", "Errors.Validation", new Dictionary<string, string[]> { ["Reason"] = ["Errors.CreditNotes.ReasonRequired"] });
        }

        var item = invoice.Items.SingleOrDefault(i => i.Id == request.InvoiceItemId);
        if (item?.TaxType is not { } taxType)
        {
            return Error.NotFound("RET-1", "Errors.SalesReturns.LineNotOnInvoice");
        }

        // The tax comes from the original line's own rate (TAX-9), worked out the way the invoice entered its prices.
        var taxed = TaxCalculator.Calculate(Money.Of(request.Amount), taxType, item.TaxRate ?? 0m, invoice.PricesIncludeTax);
        if (taxed.IsFailure)
        {
            return taxed.Error;
        }

        var total = taxed.Value.Total;
        var registered = invoice.RegisterAdjustment(total);
        if (registered.IsFailure)
        {
            return registered.Error;
        }

        var customer = await db.Set<Customer>().SingleAsync(c => c.Id == invoice.CustomerId, cancellationToken);
        var unapplied = registered.Value;
        var date = request.IssueDate ?? await InventorySupport.TodayAsync(db, tenant, clock, cancellationToken);
        var (number, display) = await CreditNoteSupport.NextNumberAsync(numbers, invoice.BranchId, cancellationToken);
        var note = CreditNote.ForAdjustment(
            number, display, invoice.BranchId, invoice.CustomerId, invoice.Id, date, request.Reason, taxed.Value.Net, taxed.Value.Tax, total - unapplied, unapplied,
            user.UserId, clock.UtcNow.UtcDateTime);
        if (note.IsFailure)
        {
            return note.Error;
        }

        db.Set<CreditNote>().Add(note.Value);
        if (unapplied.Amount > 0)
        {
            db.Set<CustomerCreditEntry>().Add(CustomerCreditEntry.Earned(customer.Id, unapplied, note.Value.Id, date));
            customer.TouchCredit();
        }

        audit.Record("CreditNote.Issued", nameof(CreditNote), note.Value.Id.ToString(), newValues: new { display, Total = total.Amount, request.Reason });
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Error.Concurrency("Errors.SalesInvoices.InvoiceChanged");
        }

        return note.Value.Id;
    }
}

[RequiresPermission(Permissions.CreditNotes.View)]
[RequiresModule(ModuleCodes.Sales)]
public sealed class GetCustomerCreditHandler(IAppDbContext db) : IHandler<GetCustomerCreditQuery, Result<CustomerCreditView>>
{
    public async Task<Result<CustomerCreditView>> HandleAsync(GetCustomerCreditQuery request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var customer = await db.Set<Customer>().AsNoTracking().Where(c => c.Id == request.CustomerId).Select(c => c.Name).SingleOrDefaultAsync(cancellationToken);
        if (customer is null)
        {
            return Error.NotFound("MST-1", "Errors.Customers.NotFound");
        }

        var notes = await db.Set<CreditNote>().AsNoTracking().Where(n => n.CustomerId == request.CustomerId).ToDictionaryAsync(n => n.Id, n => n.DisplayNumber, cancellationToken);
        var invoices = await db.Set<SalesInvoice>().AsNoTracking().Where(i => i.CustomerId == request.CustomerId).ToDictionaryAsync(i => i.Id, i => i.DisplayNumber, cancellationToken);
        var entries = await db.Set<CustomerCreditEntry>().AsNoTracking().Where(e => e.CustomerId == request.CustomerId).OrderBy(e => e.CreatedAtUtc).ToListAsync(cancellationToken);
        return new CustomerCreditView(
            request.CustomerId, customer, Money.Sum(entries.Select(e => e.Signed)).Amount,
            [.. entries.Select(e => new CustomerCreditEntryView(
                e.Id, e.Type, e.Amount.Amount, e.EntryDate, e.CreditNoteId is { } n ? notes.GetValueOrDefault(n) : null,
                e.SalesInvoiceId is { } i ? invoices.GetValueOrDefault(i) : null))]);
    }
}

[RequiresPermission(Permissions.CustomerCredit.Apply)]
[RequiresModule(ModuleCodes.Sales)]
public sealed class ApplyCustomerCreditHandler(IAppDbContext db, IBranchAccess branches, ITenantContext tenant, IClock clock, IAuditWriter audit)
    : IHandler<ApplyCustomerCreditCommand, Result>
{
    public async Task<Result> HandleAsync(ApplyCustomerCreditCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var invoice = await db.Set<SalesInvoice>().SingleOrDefaultAsync(i => i.Id == request.InvoiceId, cancellationToken);
        if (invoice is null)
        {
            return Error.NotFound("INV-1", "Errors.SalesInvoices.NotFound");
        }

        if (!await branches.CanAccessAsync(invoice.BranchId, cancellationToken))
        {
            return Error.Forbidden("BRN-3", "Errors.Branches.NoAccess");
        }

        // The customer row is read BEFORE the balance. It changes with every credit movement, so a movement that commits after this read
        // fails the save on its row version; one that commits before it is already in the balance. Reading it after the balance left a
        // window where two applications saw the same balance and both won.
        var customer = await db.Set<Customer>().SingleAsync(c => c.Id == invoice.CustomerId, cancellationToken);
        var amount = Money.Of(request.Amount);
        var available = await CreditNoteSupport.BalanceAsync(db, invoice.CustomerId, cancellationToken);
        if (amount.Amount <= 0 || amount > available)
        {
            return Error.BusinessRule("RET-5", "Errors.CustomerCredit.Insufficient");
        }

        var applied = invoice.ApplyCredit(amount);
        if (applied.IsFailure)
        {
            return applied;
        }

        customer.TouchCredit();
        var date = await InventorySupport.TodayAsync(db, tenant, clock, cancellationToken);
        db.Set<CustomerCreditEntry>().Add(CustomerCreditEntry.AppliedTo(customer.Id, amount, invoice.Id, date));
        audit.Record("CustomerCredit.Applied", nameof(SalesInvoice), invoice.Id.ToString(), newValues: new { Amount = amount.Amount, CustomerId = customer.Id });
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Error.Concurrency("Errors.CustomerCredit.Changed");
        }

        return Result.Success();
    }
}
