using Bmp.Application.Abstractions;
using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Authorization;
using Bmp.Application.Inventory;
using Bmp.Application.Querying;
using Bmp.Domain.Common;
using Bmp.Domain.Core;
using Bmp.Domain.Inventory;
using Bmp.Domain.Numbering;
using Bmp.Domain.Platform;
using Bmp.Domain.Sales;
using Microsoft.EntityFrameworkCore;

namespace Bmp.Application.Sales;

/// <summary>What the user sends back: an invoice line and how much, in that line's unit. <c>Restock</c> is false for damaged goods (RET-3).</summary>
public sealed record SalesReturnLine(Guid SalesInvoiceItemId, decimal Quantity, bool Restock, Guid? LocationId);

public sealed record ListSalesReturnsQuery(SalesReturnStatus? Status = null, Guid? InvoiceId = null, PageRequest? Page = null) : IQuery<Result<IReadOnlyList<SalesReturnSummary>>>;

public sealed record GetSalesReturnQuery(Guid Id) : IQuery<Result<SalesReturnView>>;

/// <summary>The lines of an issued invoice with how much of each can still come back, for the return form.</summary>
public sealed record GetSalesReturnableLinesQuery(Guid InvoiceId) : IQuery<Result<IReadOnlyList<SalesReturnableLine>>>;

public sealed record SalesReturnSummary(
    Guid Id, string Number, Guid SalesInvoiceId, string? InvoiceNumber, string CustomerName, SalesReturnStatus Status, DateOnly ReturnDate, decimal? Total, int Lines);

public sealed record SalesReturnView(
    Guid Id, string Number, Guid SalesInvoiceId, string? InvoiceNumber, Guid CustomerId, string CustomerName, Guid? WarehouseId, SalesReturnStatus Status,
    DateOnly ReturnDate, string? Reason, decimal Subtotal, decimal TaxTotal, decimal Total, decimal CreditApplied, decimal CreditUnapplied, DateTime? PostedAtUtc,
    IReadOnlyList<SalesReturnLineView> Lines);

public sealed record SalesReturnLineView(
    Guid Id, int LineNo, Guid SalesInvoiceItemId, string Description, decimal Quantity, decimal BaseQuantity, bool Restock, Guid? LocationId, string? TaxType,
    decimal? TaxRate, decimal NetAmount, decimal TaxAmount, decimal LineTotal);

public sealed record SalesReturnableLine(
    Guid ItemId, int LineNo, Guid? ProductId, string Description, string? UnitCode, decimal InvoicedQuantity, decimal ReturnableQuantity, decimal UnitPrice, bool IsStocked);

public sealed record CreateSalesReturnCommand(Guid InvoiceId, Guid? WarehouseId, DateOnly? ReturnDate, string? Reason, IReadOnlyList<SalesReturnLine> Lines)
    : ICommand<Result<Guid>>;

public sealed record ReviseSalesReturnCommand(Guid Id, Guid? WarehouseId, DateOnly ReturnDate, string? Reason, IReadOnlyList<SalesReturnLine> Lines) : ICommand<Result>;

public sealed record DeleteSalesReturnCommand(Guid Id) : ICommand<Result>;

/// <summary>RET-2: books the return against the invoice first (the cap is checked under the invoice's row version), then restocks and audits.</summary>
public sealed record PostSalesReturnCommand(Guid Id) : ICommand<Result>;

internal static class SalesReturnSupport
{
    /// <summary>The invoice must be issued and in a branch the member works in; each line must be one of its lines (RET-1).</summary>
    public static async Task<Result<(SalesInvoice Invoice, IReadOnlyList<SalesReturnLineInput> Inputs)>> LoadAsync(
        IAppDbContext db, IBranchAccess branches, Guid invoiceId, IReadOnlyList<SalesReturnLine> lines, bool trackInvoice, CancellationToken cancellationToken)
    {
        var query = db.Set<SalesInvoice>().Include(i => i.Items).AsQueryable();
        if (!trackInvoice)
        {
            query = query.AsNoTracking();
        }

        var invoice = await query.SingleOrDefaultAsync(i => i.Id == invoiceId, cancellationToken);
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

        var inputs = new List<SalesReturnLineInput>();
        foreach (var line in lines ?? [])
        {
            var item = invoice.Items.SingleOrDefault(i => i.Id == line.SalesInvoiceItemId);
            if (item is null)
            {
                return Error.NotFound("RET-1", "Errors.SalesReturns.LineNotOnInvoice");
            }

            inputs.Add(new SalesReturnLineInput(item.Id, item.ProductId, item.Description, item.ConversionFactor, line.Quantity, line.Restock, line.LocationId));
        }

        return (invoice, inputs);
    }

    public static async Task<Error?> CheckWarehouseAsync(IAppDbContext db, Guid branchId, Guid? warehouseId, CancellationToken cancellationToken) =>
        warehouseId is { } id && !await db.Set<Warehouse>().AnyAsync(w => w.Id == id && w.BranchId == branchId && w.Status == RecordStatus.Active, cancellationToken)
            ? Error.NotFound("WRH-1", "Errors.Warehouses.NotFound")
            : null;

    /// <summary>RET-7: with a return window configured, a return cannot be dated past it.</summary>
    public static async Task<Error?> CheckWindowAsync(IAppDbContext db, SalesInvoice invoice, DateOnly returnDate, CancellationToken cancellationToken)
    {
        var days = await db.Set<ActivitySettings>().AsNoTracking().Select(s => s.ReturnWindowDays).SingleOrDefaultAsync(cancellationToken);
        return days is { } window && returnDate > invoice.InvoiceDate.AddDays(window) ? Error.BusinessRule("RET-7", "Errors.SalesReturns.WindowClosed") : null;
    }
}

[RequiresPermission(Permissions.Invoices.View)]
[RequiresModule(ModuleCodes.Sales)]
public sealed class ListSalesReturnsHandler(IAppDbContext db) : IHandler<ListSalesReturnsQuery, Result<IReadOnlyList<SalesReturnSummary>>>
{
    public async Task<Result<IReadOnlyList<SalesReturnSummary>>> HandleAsync(ListSalesReturnsQuery request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var status = request.Status;
        var invoiceId = request.InvoiceId;
        var rows = await db.Set<SalesReturn>().AsNoTracking()
            .Where(r => (status == null || r.Status == status) && (invoiceId == null || r.SalesInvoiceId == invoiceId))
            .OrderByDescending(r => r.CreatedAtUtc).ThenByDescending(r => r.Id)
            .SliceAsync(r => new { r.Id, r.Number, r.SalesInvoiceId, r.CustomerId, r.Status, r.ReturnDate, r.Total, Lines = r.Items.Count }, request.Page, cancellationToken);
        var customerIds = rows.Rows.Select(r => r.CustomerId).Distinct().ToList();
        var invoiceIds = rows.Rows.Select(r => r.SalesInvoiceId).Distinct().ToList();
        var customers = await db.Set<Customer>().AsNoTracking().Where(c => customerIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.Name, cancellationToken);
        var numbers = await db.Set<SalesInvoice>().AsNoTracking().Where(i => invoiceIds.Contains(i.Id)).ToDictionaryAsync(i => i.Id, i => i.DisplayNumber, cancellationToken);
        return Result.Success(rows.Map(r => new SalesReturnSummary(
            r.Id, r.Number, r.SalesInvoiceId, numbers.GetValueOrDefault(r.SalesInvoiceId), customers.GetValueOrDefault(r.CustomerId, string.Empty), r.Status, r.ReturnDate,
            r.Status == SalesReturnStatus.Posted ? r.Total.Amount : null, r.Lines)));
    }
}

[RequiresPermission(Permissions.Invoices.View)]
[RequiresModule(ModuleCodes.Sales)]
public sealed class GetSalesReturnHandler(IAppDbContext db) : IHandler<GetSalesReturnQuery, Result<SalesReturnView>>
{
    public async Task<Result<SalesReturnView>> HandleAsync(GetSalesReturnQuery request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var r = await db.Set<SalesReturn>().AsNoTracking().Include(x => x.Items).SingleOrDefaultAsync(x => x.Id == request.Id, cancellationToken);
        if (r is null)
        {
            return Error.NotFound("RET-1", "Errors.SalesReturns.NotFound");
        }

        var invoice = await db.Set<SalesInvoice>().AsNoTracking().Where(i => i.Id == r.SalesInvoiceId).Select(i => new { i.DisplayNumber, i.CustomerName }).SingleAsync(cancellationToken);
        var customer = invoice.CustomerName ?? await db.Set<Customer>().AsNoTracking().Where(c => c.Id == r.CustomerId).Select(c => c.Name).SingleAsync(cancellationToken);
        return new SalesReturnView(
            r.Id, r.Number, r.SalesInvoiceId, invoice.DisplayNumber, r.CustomerId, customer, r.WarehouseId, r.Status, r.ReturnDate, r.Reason, r.Subtotal.Amount,
            r.TaxTotal.Amount, r.Total.Amount, r.CreditApplied.Amount, r.CreditUnapplied.Amount, r.PostedAtUtc,
            [.. r.Items.OrderBy(i => i.LineNo).Select(i => new SalesReturnLineView(
                i.Id, i.LineNo, i.SalesInvoiceItemId, i.Description, i.Quantity.Value, i.BaseQuantity.Value, i.Restock, i.LocationId, i.TaxType?.ToString(), i.TaxRate,
                i.NetAmount.Amount, i.TaxAmount.Amount, i.LineTotal.Amount))]);
    }
}

[RequiresPermission(Permissions.Invoices.View)]
[RequiresModule(ModuleCodes.Sales)]
public sealed class GetSalesReturnableLinesHandler(IAppDbContext db) : IHandler<GetSalesReturnableLinesQuery, Result<IReadOnlyList<SalesReturnableLine>>>
{
    public async Task<Result<IReadOnlyList<SalesReturnableLine>>> HandleAsync(GetSalesReturnableLinesQuery request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var invoice = await db.Set<SalesInvoice>().AsNoTracking().Include(i => i.Items).SingleOrDefaultAsync(i => i.Id == request.InvoiceId, cancellationToken);
        if (invoice is null)
        {
            return Error.NotFound("INV-1", "Errors.SalesInvoices.NotFound");
        }

        var units = await db.Set<Unit>().AsNoTracking().ToDictionaryAsync(u => u.Id, u => u.Code, cancellationToken);
        var productIds = invoice.Items.Where(i => i.ProductId is not null).Select(i => i.ProductId!.Value).ToList();
        var tracked = (await db.Set<Product>().AsNoTracking().Where(p => productIds.Contains(p.Id) && p.TrackInventory).Select(p => p.Id).ToListAsync(cancellationToken)).ToHashSet();

        return Result.Success<IReadOnlyList<SalesReturnableLine>>(
            [.. invoice.Items.OrderBy(i => i.LineNo).Select(i => new SalesReturnableLine(
                i.Id, i.LineNo, i.ProductId, i.Description, i.UnitId is { } u ? units.GetValueOrDefault(u) : null, i.Quantity.Value,
                Quantity.Of(i.Returnable.Value).ToBase(1m / i.ConversionFactor).Value,
                i.UnitPrice.Value, i.ProductId is { } p && tracked.Contains(p)))]);
    }
}

[RequiresPermission(Permissions.Returns.Create)]
[RequiresModule(ModuleCodes.Sales)]
public sealed class CreateSalesReturnHandler(
    IAppDbContext db, IBranchAccess branches, IDocumentNumbers numbers, ITenantContext tenant, IClock clock, IAuditWriter audit)
    : IHandler<CreateSalesReturnCommand, Result<Guid>>
{
    public async Task<Result<Guid>> HandleAsync(CreateSalesReturnCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var loaded = await SalesReturnSupport.LoadAsync(db, branches, request.InvoiceId, request.Lines, trackInvoice: false, cancellationToken);
        if (loaded.IsFailure)
        {
            return loaded.Error;
        }

        var (invoice, inputs) = loaded.Value;
        var date = request.ReturnDate ?? await InventorySupport.TodayAsync(db, tenant, clock, cancellationToken);
        var invalid = await SalesReturnSupport.CheckWarehouseAsync(db, invoice.BranchId, request.WarehouseId, cancellationToken)
            ?? await SalesReturnSupport.CheckWindowAsync(db, invoice, date, cancellationToken);
        if (invalid is not null)
        {
            return invalid;
        }

        var number = await numbers.NextAsync(DocumentType.SalesReturn, branchId: null, cancellationToken: cancellationToken);
        var created = SalesReturn.Create(number, invoice.BranchId, invoice.Id, invoice.CustomerId, request.WarehouseId ?? invoice.WarehouseId, date, request.Reason, inputs);
        if (created.IsFailure)
        {
            return created.Error;
        }

        db.Set<SalesReturn>().Add(created.Value);
        audit.Record("SalesReturn.Created", nameof(SalesReturn), created.Value.Id.ToString(), newValues: new { number, InvoiceId = invoice.Id });
        await db.SaveChangesAsync(cancellationToken);
        return created.Value.Id;
    }
}

[RequiresPermission(Permissions.Returns.Create)]
[RequiresModule(ModuleCodes.Sales)]
public sealed class ReviseSalesReturnHandler(IAppDbContext db, IBranchAccess branches, IAuditWriter audit) : IHandler<ReviseSalesReturnCommand, Result>
{
    public async Task<Result> HandleAsync(ReviseSalesReturnCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var ret = await db.Set<SalesReturn>().Include(r => r.Items).SingleOrDefaultAsync(r => r.Id == request.Id, cancellationToken);
        if (ret is null)
        {
            return Error.NotFound("RET-1", "Errors.SalesReturns.NotFound");
        }

        var loaded = await SalesReturnSupport.LoadAsync(db, branches, ret.SalesInvoiceId, request.Lines, trackInvoice: false, cancellationToken);
        if (loaded.IsFailure)
        {
            return loaded.Error;
        }

        var invalid = await SalesReturnSupport.CheckWarehouseAsync(db, ret.BranchId, request.WarehouseId, cancellationToken)
            ?? await SalesReturnSupport.CheckWindowAsync(db, loaded.Value.Invoice, request.ReturnDate, cancellationToken);
        if (invalid is not null)
        {
            return invalid;
        }

        var revised = ret.Revise(request.WarehouseId, request.ReturnDate, request.Reason, loaded.Value.Inputs);
        if (revised.IsFailure)
        {
            return revised;
        }

        audit.Record("SalesReturn.Revised", nameof(SalesReturn), ret.Id.ToString());
        await db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}

[RequiresPermission(Permissions.Returns.Create)]
[RequiresModule(ModuleCodes.Sales)]
public sealed class DeleteSalesReturnHandler(IAppDbContext db, IAuditWriter audit) : IHandler<DeleteSalesReturnCommand, Result>
{
    public async Task<Result> HandleAsync(DeleteSalesReturnCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var ret = await db.Set<SalesReturn>().Include(r => r.Items).SingleOrDefaultAsync(r => r.Id == request.Id, cancellationToken);
        if (ret is null)
        {
            return Error.NotFound("RET-1", "Errors.SalesReturns.NotFound");
        }

        var allowed = ret.CanDelete();
        if (allowed.IsFailure)
        {
            return allowed;
        }

        db.Set<SalesReturn>().Remove(ret);
        audit.Record("SalesReturn.Deleted", nameof(SalesReturn), ret.Id.ToString(), new { ret.Number });
        await db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}

[RequiresPermission(Permissions.Returns.Post)]
[RequiresModule(ModuleCodes.Sales)]
public sealed class PostSalesReturnHandler(
    IAppDbContext db, ICurrentUser user, IClock clock, IBranchAccess branches, IDocumentNumbers numbers, IStockPostingService stock, IAuditWriter audit)
    : IHandler<PostSalesReturnCommand, Result>
{
    public async Task<Result> HandleAsync(PostSalesReturnCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var ret = await db.Set<SalesReturn>().Include(r => r.Items).SingleOrDefaultAsync(r => r.Id == request.Id, cancellationToken);
        if (ret is null)
        {
            return Error.NotFound("RET-1", "Errors.SalesReturns.NotFound");
        }

        if (ret.Status != SalesReturnStatus.Draft)
        {
            return Error.BusinessRule("INV-4", "Errors.SalesReturns.AlreadyPosted");
        }

        var loaded = await SalesReturnSupport.LoadAsync(
            db, branches, ret.SalesInvoiceId,
            [.. ret.Items.Select(i => new SalesReturnLine(i.SalesInvoiceItemId, i.Quantity.Value, i.Restock, i.LocationId))], trackInvoice: true, cancellationToken);
        if (loaded.IsFailure)
        {
            return loaded.Error;
        }

        var invoice = loaded.Value.Invoice;
        var window = await SalesReturnSupport.CheckWindowAsync(db, invoice, ret.ReturnDate, cancellationToken);
        if (window is not null)
        {
            return window;
        }

        var stocked = await StockedLinesAsync(ret, invoice, cancellationToken);
        if (stocked.IsFailure)
        {
            return stocked.Error;
        }

        // What earlier returns already took off each line, so the last one can take exactly what is left (TAX-9).
        var itemIds = ret.Items.Select(i => i.SalesInvoiceItemId).ToList();
        var previous = await (
            from item in db.Set<SalesReturnItem>().AsNoTracking()
            join header in db.Set<SalesReturn>().AsNoTracking() on item.ReturnId equals header.Id
            where header.Status == SalesReturnStatus.Posted && itemIds.Contains(item.SalesInvoiceItemId)
            select new { item.SalesInvoiceItemId, item.BaseQuantity, item.NetAmount, item.TaxAmount })
            .ToListAsync(cancellationToken);

        var amounts = new List<SalesReturnLineAmounts>();
        foreach (var line in ret.Items)
        {
            var original = invoice.Items.Single(i => i.Id == line.SalesInvoiceItemId);
            // The invoice was read before this query. If a return posted in between, its quantity is in `previous` but not on the
            // invoice row we hold, so the amounts below would be worked out for goods that are already gone. Stop: the row version
            // would reject this anyway, but only after a zero-value credit note had been built.
            if (previous.Where(p => p.SalesInvoiceItemId == original.Id).Sum(p => p.BaseQuantity.Value) != original.ReturnedQuantity.Value)
            {
                return Error.Concurrency("Errors.SalesReturns.InvoiceChanged");
            }

            var net = Money.Sum(previous.Where(p => p.SalesInvoiceItemId == original.Id).Select(p => p.NetAmount));
            var tax = Money.Sum(previous.Where(p => p.SalesInvoiceItemId == original.Id).Select(p => p.TaxAmount));
            var (lineNet, lineTax) = original.ProportionOf(line.BaseQuantity, net, tax);
            amounts.Add(new SalesReturnLineAmounts(original.Id, original.TaxType, original.TaxRate, lineNet, lineTax));
        }

        var total = Money.Sum(amounts.Select(a => a.Net + a.Tax));

        // The cap (RET-2) is enforced here: the invoice row changes, so a second return of the same goods fails on its row version.
        var registered = invoice.RegisterReturn([.. ret.Items.Select(i => (i.SalesInvoiceItemId, i.BaseQuantity))], total);
        if (registered.IsFailure)
        {
            return registered.Error;
        }

        var unapplied = registered.Value;
        var posted = ret.Post(amounts, total - unapplied, unapplied, user.UserId, clock.UtcNow.UtcDateTime);
        if (posted.IsFailure)
        {
            return posted;
        }

        // RET-4: posting a return issues a credit note for its total; what the invoice could not absorb becomes customer credit (RET-5).
        var (creditNumber, creditDisplay) = await CreditNoteSupport.NextNumberAsync(numbers, invoice.BranchId, cancellationToken);
        var note = CreditNote.ForReturn(
            creditNumber, creditDisplay, invoice.BranchId, invoice.CustomerId, invoice.Id, ret.Id, ret.ReturnDate, ret.Reason, ret.Subtotal, ret.TaxTotal,
            ret.CreditApplied, ret.CreditUnapplied, user.UserId, clock.UtcNow.UtcDateTime);
        db.Set<CreditNote>().Add(note);
        if (ret.CreditUnapplied.Amount > 0)
        {
            var customer = await db.Set<Customer>().SingleAsync(c => c.Id == invoice.CustomerId, cancellationToken);
            customer.TouchCredit();
            db.Set<CustomerCreditEntry>().Add(CustomerCreditEntry.Earned(customer.Id, ret.CreditUnapplied, note.Id, ret.ReturnDate));
        }

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Error.Concurrency("Errors.SalesReturns.InvoiceChanged");
        }

        // RET-3: restocked goods come back at what they cost when sold; a damaged line only refunds.
        if (stocked.Value.Count > 0)
        {
            var sold = invoice.Items.ToDictionary(i => i.Id, i => i.SaleUnitCost);
            var movements = await stock.PostAsync(
                [.. stocked.Value.Select(s => new StockPostingLine(
                    s.Warehouse, s.Item.ProductId!.Value, s.Item.LocationId, StockMovementType.SalesReturn, s.Item.BaseQuantity,
                    sold[s.Item.SalesInvoiceItemId] ?? Cost.Zero, StockReferenceType.SalesReturn, ret.Id, s.Item.Id, ret.ReturnDate))],
                cancellationToken);
            if (movements.IsFailure)
            {
                return movements.Error;
            }
        }

        audit.Record("SalesReturn.Posted", nameof(SalesReturn), ret.Id.ToString(),
            newValues: new { ret.Number, CreditNote = creditDisplay, Total = ret.Total.Amount, ret.CreditApplied, ret.CreditUnapplied, StockLines = stocked.Value.Count });
        await db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }

    private async Task<Result<IReadOnlyList<(SalesReturnItem Item, Guid Warehouse)>>> StockedLinesAsync(SalesReturn ret, SalesInvoice invoice, CancellationToken cancellationToken)
    {
        var productIds = ret.Items.Where(i => i.ProductId is not null).Select(i => i.ProductId!.Value).Distinct().ToList();
        var tracked = (await db.Set<Product>().AsNoTracking().Where(p => productIds.Contains(p.Id) && p.TrackInventory).Select(p => p.Id).ToListAsync(cancellationToken)).ToHashSet();

        var lines = new List<(SalesReturnItem, Guid)>();
        foreach (var item in ret.Items.Where(i => i.Restock && i.ProductId is { } p && tracked.Contains(p)))
        {
            if (ret.WarehouseId is not { } warehouse)
            {
                return Error.BusinessRule("INV-9", "Errors.SalesReturns.WarehouseRequired");
            }

            lines.Add((item, warehouse));
        }

        if (lines.Count > 0 && await SalesReturnSupport.CheckWarehouseAsync(db, invoice.BranchId, ret.WarehouseId, cancellationToken) is { } bad)
        {
            return bad;
        }

        return lines;
    }
}
