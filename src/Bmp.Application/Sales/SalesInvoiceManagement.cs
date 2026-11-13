using Bmp.Application.Abstractions;
using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Authorization;
using Bmp.Application.Catalog;
using Bmp.Application.Inventory;
using Bmp.Application.Limits;
using Bmp.Application.Purchasing;
using Bmp.Application.Querying;
using Bmp.Domain.Common;
using Bmp.Domain.Core;
using Bmp.Domain.Inventory;
using Bmp.Domain.Numbering;
using Bmp.Domain.Platform;
using Bmp.Domain.Purchasing;
using Bmp.Domain.Sales;
using Microsoft.EntityFrameworkCore;

namespace Bmp.Application.Sales;

/// <summary>
/// A line as the user sends it. A product line names the product and the unit; the price is per that unit and defaults to the
/// product's list price. A line with no product is free text (delivery, a service). <c>TaxId</c> defaults to the product's tax.
/// <c>TaxExemptionReasonId</c> is required, at issue, on a line whose tax is exempt (TAX-3); on any other line it is ignored.
/// </summary>
public sealed record SalesInvoiceLine(
    Guid? ProductId, string? Description, Guid? UnitId, decimal Quantity, decimal? UnitPrice, decimal DiscountAmount, Guid? TaxId, Guid? WarehouseId,
    Guid? TaxExemptionReasonId = null);

public sealed record ListSalesInvoicesQuery(SalesInvoiceStatus? Status = null, Guid? CustomerId = null, string? Search = null, PageRequest? Page = null)
    : IQuery<Result<IReadOnlyList<SalesInvoiceSummary>>>;

public sealed record GetSalesInvoiceQuery(Guid Id) : IQuery<Result<SalesInvoiceView>>;

/// <summary>Overdue is derived (INV-5 note in the plan): an Issued invoice with a balance past its due date. It is never stored.</summary>
public sealed record SalesInvoiceSummary(
    Guid Id, string? DisplayNumber, Guid CustomerId, string CustomerName, SalesInvoiceStatus Status, DateOnly InvoiceDate, DateOnly DueDate, decimal? Total,
    decimal? Balance, bool IsOverdue, int Lines);

public sealed record SalesInvoiceView(
    Guid Id, string? DisplayNumber, Guid BranchId, Guid CustomerId, string CustomerName, string? CustomerTaxNumber, Guid? WarehouseId, SalesInvoiceStatus Status,
    DateOnly InvoiceDate, DateOnly DueDate, string? Notes, bool PricesIncludeTax, decimal Subtotal, decimal DiscountTotal, decimal TaxableTotal, decimal ZeroRatedTotal,
    decimal ExemptTotal, decimal TaxTotal, decimal Total, decimal PaidAmount, decimal CreditedAmount, decimal Balance, bool IsOverdue, DateTime? IssuedAtUtc,
    string? CancelReason, IReadOnlyList<SalesInvoiceLineView> Lines, string SellerName = "", string? SellerTaxNumber = null, string CurrencyCode = "");

public sealed record SalesInvoiceLineView(
    Guid Id, int LineNo, Guid? ProductId, string Description, Guid? UnitId, string? UnitCode, decimal Quantity, decimal BaseQuantity, decimal UnitPrice,
    decimal DiscountAmount, Guid? TaxId, TaxType? TaxType, decimal? TaxRate, decimal NetAmount, decimal TaxAmount, decimal LineTotal, Guid? WarehouseId,
    decimal ReturnedBaseQuantity, Guid? TaxExemptionReasonId = null, string? TaxExemptionReasonText = null, string? TaxExemptionReasonTextAr = null);

/// <summary>INV-1: a Draft. Dates default to today; the due date to the customer's payment terms (INV-11).</summary>
public sealed record CreateSalesInvoiceCommand(
    Guid BranchId, Guid CustomerId, DateOnly? InvoiceDate, DateOnly? DueDate, Guid? WarehouseId, string? Notes, IReadOnlyList<SalesInvoiceLine> Lines) : ICommand<Result<Guid>>;

public sealed record ReviseSalesInvoiceCommand(
    Guid Id, DateOnly InvoiceDate, DateOnly DueDate, Guid? WarehouseId, string? Notes, IReadOnlyList<SalesInvoiceLine> Lines) : ICommand<Result>;

public sealed record DeleteSalesInvoiceCommand(Guid Id) : ICommand<Result>;

/// <summary>INV-2: validate, number (gapless, last), snapshot, stock out, audit: one transaction.</summary>
public sealed record IssueSalesInvoiceCommand(Guid Id) : ICommand<Result>;

/// <summary>INV-6: cancel an unpaid, unreturned invoice. The reason is mandatory; the number is kept and the stock goes back.</summary>
public sealed record CancelSalesInvoiceCommand(Guid Id, string? Reason) : ICommand<Result>;

/// <summary>INV-4: the one change an Issued invoice accepts.</summary>
public sealed record UpdateSalesInvoiceNotesCommand(Guid Id, string? Notes) : ICommand<Result>;

internal static class SalesInvoiceSupport
{
    /// <summary>Product lines get the unit factor (MST-5), the product's name, its list price and its default tax when none is given.</summary>
    public static async Task<Result<(IReadOnlyList<SalesInvoiceLineInput> Inputs, IReadOnlyDictionary<Guid, string> Names)>> ToInputsAsync(
        IAppDbContext db, IPermissionService permissions, IReadOnlyList<SalesInvoiceLine> lines, CancellationToken cancellationToken)
    {
        if (lines is null || lines.Count == 0)
        {
            return Error.Validation("INV-2", "Errors.Validation", new Dictionary<string, string[]> { ["Lines"] = ["Errors.SalesInvoices.NoLines"] });
        }

        var productIds = lines.Where(l => l.ProductId is not null).Select(l => l.ProductId!.Value).Distinct().ToList();
        var products = await db.Set<Product>().AsNoTracking().Where(p => productIds.Contains(p.Id))
            .Select(p => new { p.Id, p.Name, p.TaxId, p.Status })
            .ToDictionaryAsync(p => p.Id, cancellationToken);
        var units = await db.Set<ProductUnit>().AsNoTracking().Where(u => productIds.Contains(u.ProductId))
            .Select(u => new { u.ProductId, u.UnitId, u.ConversionFactor })
            .ToListAsync(cancellationToken);
        var prices = await db.Set<ProductPrice>().AsNoTracking().Where(p => productIds.Contains(p.ProductId))
            .Select(p => new { p.ProductId, p.UnitId, p.Price })
            .ToListAsync(cancellationToken);

        var taxIds = lines.Where(l => l.TaxId is not null).Select(l => l.TaxId!.Value).Distinct().ToList();
        var knownTaxes = await db.Set<Tax>().AsNoTracking().Where(t => taxIds.Contains(t.Id) && t.Status == RecordStatus.Active).Select(t => t.Id).ToListAsync(cancellationToken);
        if (taxIds.Except(knownTaxes).Any())
        {
            return Error.NotFound("TAX-1", "Errors.Taxes.NotFound");
        }

        // TAX-3: a reason that is not one of this business's active reasons is refused while the invoice is still a draft.
        var reasonIds = lines.Where(l => l.TaxExemptionReasonId is not null).Select(l => l.TaxExemptionReasonId!.Value).Distinct().ToList();
        if (reasonIds.Count > 0)
        {
            var knownReasons = await db.Set<TaxExemptionReason>().AsNoTracking()
                .Where(r => reasonIds.Contains(r.Id) && r.Status == RecordStatus.Active).Select(r => r.Id).ToListAsync(cancellationToken);
            if (reasonIds.Except(knownReasons).Any())
            {
                return Error.NotFound("TAX-3", "Errors.Taxes.ReasonNotFound");
            }
        }

        var access = await permissions.GetAccessAsync(cancellationToken);
        var inputs = new List<SalesInvoiceLineInput>();
        foreach (var line in lines)
        {
            if (line.DiscountAmount > 0 && access?.Has(Permissions.Invoices.Discount) != true)
            {
                return Error.Forbidden("INV-8", "Errors.SalesInvoices.DiscountNotAllowed");
            }

            if (line.ProductId is not { } productId)
            {
                if (line.UnitPrice is null)
                {
                    return Error.Validation("INV-2", "Errors.Validation", new Dictionary<string, string[]> { ["UnitPrice"] = ["Errors.SalesInvoices.PriceInvalid"] });
                }

                inputs.Add(new SalesInvoiceLineInput(null, line.Description, null, 1m, line.Quantity, line.UnitPrice.Value, line.DiscountAmount, line.TaxId, line.WarehouseId, line.TaxExemptionReasonId));
                continue;
            }

            if (!products.TryGetValue(productId, out var product))
            {
                return Error.NotFound("MST-3", "Errors.Products.NotFound");
            }

            if (product.Status != RecordStatus.Active)
            {
                return Error.BusinessRule("MST-3", "Errors.Stock.ProductInactive");
            }

            var unit = units.SingleOrDefault(u => u.ProductId == productId && u.UnitId == line.UnitId);
            if (unit is null)
            {
                return Error.NotFound("MST-5", "Errors.Products.UnitNotFound");
            }

            var list = prices.FirstOrDefault(p => p.ProductId == productId && p.UnitId == unit.UnitId)?.Price;
            if (line.UnitPrice is null && list is null)
            {
                return Error.Validation("INV-2", "Errors.Validation", new Dictionary<string, string[]> { ["UnitPrice"] = ["Errors.SalesInvoices.NoListPrice"] });
            }

            // Selling at a price other than the list price takes Invoices.EditPrice.
            if (line.UnitPrice is { } typed && list is { } listed && typed != listed.Amount && access?.Has(Permissions.Invoices.EditPrice) != true)
            {
                return Error.Forbidden("INV-8", "Errors.SalesInvoices.PriceEditNotAllowed");
            }

            inputs.Add(new SalesInvoiceLineInput(
                productId, line.Description, unit.UnitId, unit.ConversionFactor, line.Quantity, line.UnitPrice ?? list!.Value.Amount, line.DiscountAmount,
                line.TaxId ?? product.TaxId, line.WarehouseId, line.TaxExemptionReasonId));
        }

        return (inputs, products.ToDictionary(p => p.Key, p => p.Value.Name));
    }

    public static void DescribeProductLines(SalesInvoice invoice, IReadOnlyDictionary<Guid, string> names)
    {
        foreach (var item in invoice.Items.Where(i => i.ProductId is not null && string.IsNullOrWhiteSpace(i.Description)))
        {
            item.DescribeAs(names[item.ProductId!.Value]);
        }
    }

    /// <summary>MST-1: a customer that does not exist or has been switched off takes no new invoices.</summary>
    public static async Task<Error?> CheckCustomerAsync(IAppDbContext db, Guid customerId, CancellationToken cancellationToken)
    {
        var status = await db.Set<Customer>().AsNoTracking().Where(c => c.Id == customerId).Select(c => (RecordStatus?)c.Status).SingleOrDefaultAsync(cancellationToken);
        return status switch
        {
            null => Error.NotFound("MST-1", "Errors.Customers.NotFound"),
            RecordStatus.Active => null,
            _ => Error.BusinessRule("MST-1", "Errors.Customers.Inactive"),
        };
    }

    /// <summary>Σ of what the customer still owes on issued invoices.</summary>
    public static async Task<Money> OutstandingAsync(IAppDbContext db, Guid customerId, Guid exceptInvoiceId, CancellationToken cancellationToken)
    {
        var rows = await db.Set<SalesInvoice>().AsNoTracking()
            .Where(i => i.CustomerId == customerId && (i.Status == SalesInvoiceStatus.Issued || i.Status == SalesInvoiceStatus.PartiallyPaid) && i.Id != exceptInvoiceId)
            .Select(i => new { i.Total, i.PaidAmount, i.CreditedAmount })
            .ToListAsync(cancellationToken);
        return Money.Sum(rows.Select(r => r.Total - r.PaidAmount - r.CreditedAmount));
    }

    public static bool IsOverdue(SalesInvoiceStatus status, Money balance, DateOnly due, DateOnly today) =>
        status.IsOpen() && balance.Amount > 0 && due < today;
}

[RequiresPermission(Permissions.Invoices.View)]
[RequiresModule(ModuleCodes.Sales)]
public sealed class ListSalesInvoicesHandler(IAppDbContext db, ITenantContext tenant, IClock clock)
    : IHandler<ListSalesInvoicesQuery, Result<IReadOnlyList<SalesInvoiceSummary>>>
{
    public async Task<Result<IReadOnlyList<SalesInvoiceSummary>>> HandleAsync(ListSalesInvoicesQuery request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var status = request.Status;
        var customer = request.CustomerId;
        var term = string.IsNullOrWhiteSpace(request.Search) ? null : request.Search.Trim();
        var today = await InventorySupport.TodayAsync(db, tenant, clock, cancellationToken);
        var rows = await db.Set<SalesInvoice>().AsNoTracking()
            .Where(i => (status == null || i.Status == status) && (customer == null || i.CustomerId == customer)
                && (term == null || (i.DisplayNumber != null && i.DisplayNumber.Contains(term))))
            .OrderByDescending(i => i.CreatedAtUtc).ThenByDescending(i => i.Id)
            .SliceAsync(
                i => new { i.Id, i.DisplayNumber, i.CustomerId, i.Status, i.InvoiceDate, i.DueDate, i.Total, i.PaidAmount, i.CreditedAmount, Lines = i.Items.Count },
                request.Page, cancellationToken);
        var customerIds = rows.Rows.Select(r => r.CustomerId).Distinct().ToList();
        var customers = await db.Set<Customer>().AsNoTracking().Where(c => customerIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.Name, cancellationToken);

        return Result.Success(rows.Map(i =>
        {
            var balance = i.Total - i.PaidAmount - i.CreditedAmount;
            var financial = i.Status != SalesInvoiceStatus.Draft;
            return new SalesInvoiceSummary(
                i.Id, i.DisplayNumber, i.CustomerId, customers.GetValueOrDefault(i.CustomerId, string.Empty), i.Status, i.InvoiceDate, i.DueDate,
                financial ? i.Total.Amount : null, financial ? balance.Amount : null, SalesInvoiceSupport.IsOverdue(i.Status, balance, i.DueDate, today), i.Lines);
        }));
    }
}

[RequiresPermission(Permissions.Invoices.View)]
[RequiresModule(ModuleCodes.Sales)]
public sealed class GetSalesInvoiceHandler(IAppDbContext db, ITenantContext tenant, IClock clock) : IHandler<GetSalesInvoiceQuery, Result<SalesInvoiceView>>
{
    public async Task<Result<SalesInvoiceView>> HandleAsync(GetSalesInvoiceQuery request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var i = await db.Set<SalesInvoice>().AsNoTracking().Include(x => x.Items).SingleOrDefaultAsync(x => x.Id == request.Id, cancellationToken);
        if (i is null)
        {
            return Error.NotFound("INV-1", "Errors.SalesInvoices.NotFound");
        }

        var customer = i.CustomerName ?? await db.Set<Customer>().AsNoTracking().Where(c => c.Id == i.CustomerId).Select(c => c.Name).SingleAsync(cancellationToken);
        var units = await db.Set<Unit>().AsNoTracking().ToDictionaryAsync(u => u.Id, u => u.Code, cancellationToken);
        var today = await InventorySupport.TodayAsync(db, tenant, clock, cancellationToken);
        var seller = await db.Set<Activity>().AsNoTracking().Where(a => a.Id == tenant.ActivityId).Select(a => new { a.Name, a.TaxNumber, a.CurrencyCode }).SingleOrDefaultAsync(cancellationToken);

        return new SalesInvoiceView(
            i.Id, i.DisplayNumber, i.BranchId, i.CustomerId, customer, i.CustomerTaxNumber, i.WarehouseId, i.Status, i.InvoiceDate, i.DueDate, i.Notes,
            i.PricesIncludeTax, i.Subtotal.Amount, i.DiscountTotal.Amount, i.TaxableTotal.Amount, i.ZeroRatedTotal.Amount, i.ExemptTotal.Amount, i.TaxTotal.Amount,
            i.Total.Amount, i.PaidAmount.Amount, i.CreditedAmount.Amount, i.Balance.Amount, SalesInvoiceSupport.IsOverdue(i.Status, i.Balance, i.DueDate, today),
            i.IssuedAtUtc, i.CancelReason,
            [.. i.Items.OrderBy(l => l.LineNo).Select(l => new SalesInvoiceLineView(
                l.Id, l.LineNo, l.ProductId, l.Description, l.UnitId, l.UnitId is { } u ? units.GetValueOrDefault(u) : null, l.Quantity.Value, l.BaseQuantity.Value,
                l.UnitPrice.Value, l.DiscountAmount.Amount, l.TaxId, l.TaxType, l.TaxRate, l.NetAmount.Amount, l.TaxAmount.Amount, l.LineTotal.Amount, l.WarehouseId,
                l.ReturnedQuantity.Value, l.TaxExemptionReasonId, l.TaxExemptionReasonText, l.TaxExemptionReasonTextAr))],
            seller?.Name ?? string.Empty, seller?.TaxNumber, seller?.CurrencyCode ?? string.Empty);
    }
}

[RequiresPermission(Permissions.Invoices.Create)]
[RequiresModule(ModuleCodes.Sales)]
public sealed class CreateSalesInvoiceHandler(
    IAppDbContext db, IBranchAccess branches, IPermissionService permissions, ITenantContext tenant, IClock clock, IAuditWriter audit)
    : IHandler<CreateSalesInvoiceCommand, Result<Guid>>
{
    public async Task<Result<Guid>> HandleAsync(CreateSalesInvoiceCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var invalid = await PurchasingSupport.CheckBranchAndWarehouseAsync(db, branches, request.BranchId, request.WarehouseId, cancellationToken)
            ?? await SalesInvoiceSupport.CheckCustomerAsync(db, request.CustomerId, cancellationToken);
        if (invalid is not null)
        {
            return invalid;
        }

        var inputs = await SalesInvoiceSupport.ToInputsAsync(db, permissions, request.Lines, cancellationToken);
        if (inputs.IsFailure)
        {
            return inputs.Error;
        }

        var today = await InventorySupport.TodayAsync(db, tenant, clock, cancellationToken);
        var invoiceDate = request.InvoiceDate ?? today;
        var terms = await db.Set<Customer>().AsNoTracking().Where(c => c.Id == request.CustomerId).Select(c => c.PaymentTermDays).SingleAsync(cancellationToken)
            ?? await db.Set<ActivitySettings>().AsNoTracking().Select(s => s.DefaultPaymentTermDays).SingleOrDefaultAsync(cancellationToken);
        var dueDate = request.DueDate ?? invoiceDate.AddDays(terms);

        var created = SalesInvoice.Create(request.BranchId, request.CustomerId, invoiceDate, dueDate, request.WarehouseId, request.Notes, inputs.Value.Inputs);
        if (created.IsFailure)
        {
            return created.Error;
        }

        SalesInvoiceSupport.DescribeProductLines(created.Value, inputs.Value.Names);
        db.Set<SalesInvoice>().Add(created.Value);
        audit.Record("SalesInvoice.Created", nameof(SalesInvoice), created.Value.Id.ToString(), newValues: new { request.CustomerId });
        await db.SaveChangesAsync(cancellationToken);
        return created.Value.Id;
    }
}

[RequiresPermission(Permissions.Invoices.Create)]
[RequiresModule(ModuleCodes.Sales)]
public sealed class ReviseSalesInvoiceHandler(IAppDbContext db, IBranchAccess branches, IPermissionService permissions, IAuditWriter audit)
    : IHandler<ReviseSalesInvoiceCommand, Result>
{
    public async Task<Result> HandleAsync(ReviseSalesInvoiceCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var invoice = await db.Set<SalesInvoice>().Include(i => i.Items).SingleOrDefaultAsync(i => i.Id == request.Id, cancellationToken);
        if (invoice is null)
        {
            return Error.NotFound("INV-1", "Errors.SalesInvoices.NotFound");
        }

        var inputs = await SalesInvoiceSupport.ToInputsAsync(db, permissions, request.Lines, cancellationToken);
        if (inputs.IsFailure)
        {
            return inputs.Error;
        }

        var invalid = await PurchasingSupport.CheckBranchAndWarehouseAsync(db, branches, invoice.BranchId, request.WarehouseId, cancellationToken);
        if (invalid is not null)
        {
            return invalid;
        }

        var revised = invoice.Revise(request.InvoiceDate, request.DueDate, request.WarehouseId, request.Notes, inputs.Value.Inputs);
        if (revised.IsFailure)
        {
            return revised;
        }

        SalesInvoiceSupport.DescribeProductLines(invoice, inputs.Value.Names);
        audit.Record("SalesInvoice.Revised", nameof(SalesInvoice), invoice.Id.ToString());
        await db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}

[RequiresPermission(Permissions.Invoices.Create)]
[RequiresModule(ModuleCodes.Sales)]
public sealed class DeleteSalesInvoiceHandler(IAppDbContext db, IAuditWriter audit) : IHandler<DeleteSalesInvoiceCommand, Result>
{
    public async Task<Result> HandleAsync(DeleteSalesInvoiceCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var invoice = await db.Set<SalesInvoice>().Include(i => i.Items).SingleOrDefaultAsync(i => i.Id == request.Id, cancellationToken);
        if (invoice is null)
        {
            return Error.NotFound("INV-1", "Errors.SalesInvoices.NotFound");
        }

        var allowed = invoice.CanDelete();
        if (allowed.IsFailure)
        {
            return allowed;
        }

        db.Set<SalesInvoice>().Remove(invoice);
        audit.Record("SalesInvoice.Deleted", nameof(SalesInvoice), invoice.Id.ToString());
        await db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}

[RequiresPermission(Permissions.Invoices.Create)]
[RequiresModule(ModuleCodes.Sales)]
public sealed class UpdateSalesInvoiceNotesHandler(IAppDbContext db, IAuditWriter audit) : IHandler<UpdateSalesInvoiceNotesCommand, Result>
{
    public async Task<Result> HandleAsync(UpdateSalesInvoiceNotesCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var invoice = await db.Set<SalesInvoice>().SingleOrDefaultAsync(i => i.Id == request.Id, cancellationToken);
        if (invoice is null)
        {
            return Error.NotFound("INV-1", "Errors.SalesInvoices.NotFound");
        }

        var updated = invoice.UpdateNotes(request.Notes);
        if (updated.IsFailure)
        {
            return updated;
        }

        audit.Record("SalesInvoice.NotesUpdated", nameof(SalesInvoice), invoice.Id.ToString());
        await db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}

/// <summary>
/// MAX_INVOICES_MONTH counts the invoices issued in the Activity's calendar month, drafts excluded and cancelled ones included (PLN-9).
/// Whole-Activity count: the branch scope of the member who issues must not lower it, so it names the tenant itself (AllowlistTests).
/// </summary>
internal sealed class InvoiceMonthLimitCounter(IAppDbContext db, ITenantContext tenant, IClock clock) : ILimitCounter
{
    public string LimitKey => LimitKeys.MaxInvoicesMonth;

    public async Task<long> CountAsync(CancellationToken cancellationToken)
    {
        var today = await InventorySupport.TodayAsync(db, tenant, clock, cancellationToken);
        var monthStart = new DateOnly(today.Year, today.Month, 1);
        return await db.Set<SalesInvoice>().IgnoreQueryFilters()
            .LongCountAsync(i => i.ActivityId == tenant.ActivityId && i.Status != SalesInvoiceStatus.Draft && i.InvoiceDate >= monthStart, cancellationToken);
    }
}

[RequiresPermission(Permissions.Invoices.Issue)]
[RequiresModule(ModuleCodes.Sales)]
public sealed class IssueSalesInvoiceHandler(
    IAppDbContext db, ICurrentUser user, IClock clock, IBranchAccess branches, IPermissionService permissions, IDocumentNumbers numbers,
    ITaxRateResolver taxRates, IStockPostingService stock, ILimitGuard limits, IAuditWriter audit) : IHandler<IssueSalesInvoiceCommand, Result>
{
    public async Task<Result> HandleAsync(IssueSalesInvoiceCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var invoice = await db.Set<SalesInvoice>().Include(i => i.Items).SingleOrDefaultAsync(i => i.Id == request.Id, cancellationToken);
        if (invoice is null)
        {
            return Error.NotFound("INV-1", "Errors.SalesInvoices.NotFound");
        }

        if (invoice.Status != SalesInvoiceStatus.Draft)
        {
            return Error.BusinessRule("INV-4", "Errors.SalesInvoices.AlreadyIssued");
        }

        if (!await branches.CanAccessAsync(invoice.BranchId, cancellationToken))
        {
            return Error.Forbidden("BRN-3", "Errors.Branches.NoAccess");
        }

        // 1. Validate everything that can be checked before a number is spent (INV-2).
        var customer = await db.Set<Customer>().AsNoTracking().SingleAsync(c => c.Id == invoice.CustomerId, cancellationToken);
        if (!customer.IsActive)
        {
            return Error.BusinessRule("MST-1", "Errors.Customers.Inactive");
        }

        var stocked = await StockedLinesAsync(invoice, cancellationToken);
        if (stocked.IsFailure)
        {
            return stocked.Error;
        }

        var taxes = await ResolveTaxesAsync(invoice, cancellationToken);
        if (taxes.IsFailure)
        {
            return taxes.Error;
        }

        // TAX-3: every exempt line names an active reason, checked before a number is spent.
        var reasons = await ResolveExemptionReasonsAsync(invoice, taxes.Value, cancellationToken);
        if (reasons.IsFailure)
        {
            return reasons.Error;
        }

        // The monthly plan limit is judged inside this transaction, before a number is spent (PLN-9).
        var room = await limits.EnsureCanAddAsync(LimitKeys.MaxInvoicesMonth, 1, cancellationToken);
        if (room.IsFailure)
        {
            return room.Error;
        }

        var settings = await db.Set<ActivitySettings>().AsNoTracking().SingleAsync(cancellationToken);

        // 2. The number is allocated after every check that can fail cheaply: a failure above consumes none (INV-3, R9).
        var displayNumber = await numbers.NextAsync(DocumentType.Invoice, invoice.BranchId, invoice.Series, cancellationToken: cancellationToken);

        // 3. Snapshot: taxes and customer details are copied onto the document and never recomputed (INV-7).
        var issued = invoice.Issue(
            new SalesInvoiceIssueContext(
                PurchaseInvoiceSupport.CounterOf(displayNumber), displayNumber, customer.Name, customer.TaxNumber,
                string.Join(", ", new[] { customer.AddressLine, customer.City }.Where(s => !string.IsNullOrWhiteSpace(s))),
                settings.PricesIncludeTax, taxes.Value, reasons.Value),
            user.UserId, clock.UtcNow.UtcDateTime);
        if (issued.IsFailure)
        {
            return issued;
        }

        // The credit limit is judged on the frozen total, so it needs the issued figures (MST-2).
        var limit = await CheckCreditLimitAsync(invoice, customer, cancellationToken);
        if (limit is not null)
        {
            return limit;
        }

        // 4. Stock out at the current average cost (STK-8, INV-9). A shortage rejects the whole issue (STK-10).
        if (stocked.Value.Count > 0)
        {
            var movements = await stock.PostAsync(
                [.. stocked.Value.Select(s => new StockPostingLine(
                    s.Warehouse, s.Item.ProductId!.Value, null, StockMovementType.Sale, s.Item.BaseQuantity, null,
                    StockReferenceType.Invoice, invoice.Id, s.Item.Id, invoice.InvoiceDate))],
                cancellationToken);
            if (movements.IsFailure)
            {
                return movements.Error;
            }

            for (var n = 0; n < stocked.Value.Count; n++)
            {
                stocked.Value[n].Item.RecordSaleCost(movements.Value[n].UnitCost);
            }
        }

        // TAX-4: from the first issued invoice on, whether prices include tax can no longer change.
        // Set in the database only while still open, so a crowd of issues at the same moment does not collide on the settings row.
        var lockedAt = clock.UtcNow.UtcDateTime;
        await db.Set<ActivitySettings>().Where(s => s.PricesIncludeTaxLockedAtUtc == null)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.PricesIncludeTaxLockedAtUtc, lockedAt), cancellationToken);

        audit.Record("SalesInvoice.Issued", nameof(SalesInvoice), invoice.Id.ToString(),
            newValues: new { invoice.DisplayNumber, Total = invoice.Total.Amount, StockLines = stocked.Value.Count });
        await db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }

    private async Task<Error?> CheckCreditLimitAsync(SalesInvoice invoice, Customer customer, CancellationToken cancellationToken)
    {
        if (customer.CreditLimit is not { } limit)
        {
            return null;
        }

        var outstanding = await SalesInvoiceSupport.OutstandingAsync(db, customer.Id, invoice.Id, cancellationToken);
        if (outstanding + invoice.Total <= limit)
        {
            return null;
        }

        var access = await permissions.GetAccessAsync(cancellationToken);
        return access?.Has(Permissions.Invoices.OverrideCreditLimit) == true ? null : Error.BusinessRule("MST-2", "Errors.SalesInvoices.CreditLimitExceeded");
    }

    /// <summary>Each stocked line needs an active warehouse in the invoice's branch (the line's own, else the invoice's).</summary>
    private async Task<Result<IReadOnlyList<(SalesInvoiceItem Item, Guid Warehouse)>>> StockedLinesAsync(SalesInvoice invoice, CancellationToken cancellationToken)
    {
        var productIds = invoice.Items.Where(i => i.ProductId is not null).Select(i => i.ProductId!.Value).Distinct().ToList();
        var tracked = (await db.Set<Product>().AsNoTracking().Where(p => productIds.Contains(p.Id) && p.TrackInventory).Select(p => p.Id).ToListAsync(cancellationToken)).ToHashSet();
        var warehouses = (await db.Set<Warehouse>().AsNoTracking().Where(w => w.BranchId == invoice.BranchId && w.Status == RecordStatus.Active).Select(w => w.Id).ToListAsync(cancellationToken)).ToHashSet();

        var lines = new List<(SalesInvoiceItem, Guid)>();
        foreach (var item in invoice.Items.Where(i => i.ProductId is { } p && tracked.Contains(p)))
        {
            var warehouse = item.WarehouseId ?? invoice.WarehouseId;
            if (warehouse is null)
            {
                return Error.BusinessRule("INV-9", "Errors.SalesInvoices.WarehouseRequired");
            }

            if (!warehouses.Contains(warehouse.Value))
            {
                return Error.NotFound("WRH-1", "Errors.Warehouses.NotFound");
            }

            lines.Add((item, warehouse.Value));
        }

        return lines;
    }

    /// <summary>TAX-3: the wording of the reason on each exempt line. A line without a reason, or with one that was switched off, refuses the issue.</summary>
    private async Task<Result<IReadOnlyDictionary<Guid, ExemptionWording>>> ResolveExemptionReasonsAsync(
        SalesInvoice invoice, IReadOnlyDictionary<Guid, ResolvedTaxRate> taxes, CancellationToken cancellationToken)
    {
        var exempt = invoice.Items.Where(i => i.TaxId is { } id && taxes.TryGetValue(id, out var rate) && rate.Type == TaxType.Exempt).ToList();
        var ids = exempt.Where(i => i.TaxExemptionReasonId is not null).Select(i => i.TaxExemptionReasonId!.Value).Distinct().ToList();
        var texts = await db.Set<TaxExemptionReason>().AsNoTracking().Where(r => ids.Contains(r.Id) && r.Status == RecordStatus.Active)
            .ToDictionaryAsync(r => r.Id, r => new ExemptionWording(r.Text, r.TextAr), cancellationToken);

        var missing = exempt.Where(i => i.TaxExemptionReasonId is not { } reason || !texts.ContainsKey(reason)).ToList();
        if (missing.Count > 0)
        {
            return Error.Validation(
                "TAX-3", "Errors.Validation",
                missing.ToDictionary(i => $"Lines[{i.LineNo}].ExemptionReason", _ => new[] { "Errors.Tax.ExemptionReasonRequired" }));
        }

        return texts;
    }

    private async Task<Result<IReadOnlyDictionary<Guid, ResolvedTaxRate>>> ResolveTaxesAsync(SalesInvoice invoice, CancellationToken cancellationToken)
    {
        var resolved = new Dictionary<Guid, ResolvedTaxRate>();
        var ids = invoice.Items.Where(i => i.TaxId is not null).Select(i => i.TaxId!.Value).Distinct().ToList();
        var active = (await db.Set<Tax>().AsNoTracking().Where(t => ids.Contains(t.Id) && t.Status == RecordStatus.Active).Select(t => t.Id).ToListAsync(cancellationToken)).ToHashSet();

        foreach (var id in ids)
        {
            if (!active.Contains(id))
            {
                return Error.BusinessRule("TAX-8", "Errors.SalesInvoices.TaxInactive"); // a switched-off tax takes no new documents
            }

            // TAX-7: the rate in force on the invoice date, not today's.
            var rate = await taxRates.ResolveAsync(id, invoice.InvoiceDate, cancellationToken);
            if (rate.IsFailure)
            {
                return rate.Error;
            }

            resolved[id] = new ResolvedTaxRate(rate.Value.TaxType, rate.Value.Rate);
        }

        return resolved;
    }
}

[RequiresPermission(Permissions.Invoices.Cancel)]
[RequiresModule(ModuleCodes.Sales)]
public sealed class CancelSalesInvoiceHandler(
    IAppDbContext db, ICurrentUser user, IClock clock, IBranchAccess branches, IStockPostingService stock, IAuditWriter audit)
    : IHandler<CancelSalesInvoiceCommand, Result>
{
    public async Task<Result> HandleAsync(CancelSalesInvoiceCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var invoice = await db.Set<SalesInvoice>().Include(i => i.Items).SingleOrDefaultAsync(i => i.Id == request.Id, cancellationToken);
        if (invoice is null)
        {
            return Error.NotFound("INV-1", "Errors.SalesInvoices.NotFound");
        }

        if (!await branches.CanAccessAsync(invoice.BranchId, cancellationToken))
        {
            return Error.Forbidden("BRN-3", "Errors.Branches.NoAccess");
        }

        var cancelled = invoice.Cancel(request.Reason, user.UserId, clock.UtcNow.UtcDateTime);
        if (cancelled.IsFailure)
        {
            return cancelled;
        }

        // A payment or return landing at the same moment changes the invoice row, so this save fails rather than cancelling a settled invoice (INV-6).
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Error.Concurrency("Errors.SalesInvoices.InvoiceChanged");
        }

        // INV-9: every sale movement of this invoice goes back at its own cost (STK-3).
        var sold = await db.Set<StockMovement>().AsNoTracking()
            .Where(m => m.ReferenceType == StockReferenceType.Invoice && m.ReferenceId == invoice.Id && m.MovementType == StockMovementType.Sale && m.ReversalOfMovementId == null)
            .Select(m => m.Id)
            .ToListAsync(cancellationToken);
        foreach (var movementId in sold)
        {
            var reversed = await stock.ReverseAsync(movementId, StockReferenceType.Invoice, invoice.Id, invoice.InvoiceDate, cancellationToken);
            if (reversed.IsFailure)
            {
                return reversed.Error;
            }
        }

        audit.Record("SalesInvoice.Cancelled", nameof(SalesInvoice), invoice.Id.ToString(),
            newValues: new { invoice.DisplayNumber, invoice.CancelReason, StockLines = sold.Count });
        await db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}
