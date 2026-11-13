using Bmp.Application.Abstractions;
using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Authorization;
using Bmp.Application.Inventory;
using Bmp.Application.Querying;
using Bmp.Domain.Common;
using Bmp.Domain.Core;
using Bmp.Domain.Inventory;
using Bmp.Domain.Numbering;
using Bmp.Domain.Purchasing;
using Microsoft.EntityFrameworkCore;

namespace Bmp.Application.Purchasing;

/// <summary>What the user sends back: an invoice line and how much, in that line's unit.</summary>
public sealed record PurchaseReturnLine(Guid PurchaseInvoiceItemId, decimal Quantity, Guid? LocationId);

public sealed record ListPurchaseReturnsQuery(PurchaseReturnStatus? Status = null, Guid? InvoiceId = null, PageRequest? Page = null) : IQuery<Result<IReadOnlyList<PurchaseReturnSummary>>>;

public sealed record GetPurchaseReturnQuery(Guid Id) : IQuery<Result<PurchaseReturnView>>;

/// <summary>The lines of a posted invoice with how much of each can still go back, for the return form.</summary>
public sealed record GetReturnableLinesQuery(Guid InvoiceId) : IQuery<Result<IReadOnlyList<ReturnableLine>>>;

public sealed record PurchaseReturnSummary(
    Guid Id, string Number, Guid PurchaseInvoiceId, string? InvoiceNumber, string SupplierName, PurchaseReturnStatus Status, DateOnly ReturnDate, decimal? Total, int Lines);

public sealed record PurchaseReturnView(
    Guid Id, string Number, Guid PurchaseInvoiceId, string? InvoiceNumber, Guid SupplierId, string SupplierName, Guid? WarehouseId, PurchaseReturnStatus Status,
    DateOnly ReturnDate, string? Reason, decimal Subtotal, decimal TaxTotal, decimal Total, decimal CreditApplied, decimal CreditUnapplied, DateTime? PostedAtUtc,
    IReadOnlyList<PurchaseReturnLineView> Lines);

public sealed record PurchaseReturnLineView(
    Guid Id, int LineNo, Guid PurchaseInvoiceItemId, string Description, decimal Quantity, decimal BaseQuantity, Guid? LocationId, string? TaxType, decimal? TaxRate,
    decimal NetAmount, decimal TaxAmount, decimal LineTotal);

public sealed record ReturnableLine(
    Guid ItemId, int LineNo, Guid? ProductId, string Description, string? UnitCode, decimal PurchasedQuantity, decimal ReturnableQuantity, decimal UnitCost, bool IsStocked);

public sealed record CreatePurchaseReturnCommand(Guid InvoiceId, Guid? WarehouseId, DateOnly? ReturnDate, string? Reason, IReadOnlyList<PurchaseReturnLine> Lines)
    : ICommand<Result<Guid>>;

public sealed record RevisePurchaseReturnCommand(Guid Id, Guid? WarehouseId, DateOnly ReturnDate, string? Reason, IReadOnlyList<PurchaseReturnLine> Lines) : ICommand<Result>;

public sealed record DeletePurchaseReturnCommand(Guid Id) : ICommand<Result>;

/// <summary>PUR-4: books the return against the invoice first (the cap is checked under the invoice's row version), then numbers it and takes the stock out.</summary>
public sealed record PostPurchaseReturnCommand(Guid Id) : ICommand<Result>;

internal static class PurchaseReturnSupport
{
    /// <summary>The invoice must be posted and in a branch the member works in; each line must be one of its lines.</summary>
    public static async Task<Result<(PurchaseInvoice Invoice, IReadOnlyList<PurchaseReturnLineInput> Inputs)>> LoadAsync(
        IAppDbContext db, IBranchAccess branches, Guid invoiceId, IReadOnlyList<PurchaseReturnLine> lines, bool trackInvoice, CancellationToken cancellationToken)
    {
        var query = db.Set<PurchaseInvoice>().Include(i => i.Items).AsQueryable();
        if (!trackInvoice)
        {
            query = query.AsNoTracking();
        }

        var invoice = await query.SingleOrDefaultAsync(i => i.Id == invoiceId, cancellationToken);
        if (invoice is null)
        {
            return Error.NotFound("PUR-1", "Errors.PurchaseInvoices.NotFound");
        }

        if (invoice.Status != PurchaseInvoiceStatus.Posted)
        {
            return Error.BusinessRule("PUR-4", "Errors.PurchaseReturns.InvoiceNotPosted");
        }

        if (!await branches.CanAccessAsync(invoice.BranchId, cancellationToken))
        {
            return Error.Forbidden("BRN-3", "Errors.Branches.NoAccess");
        }

        var inputs = new List<PurchaseReturnLineInput>();
        foreach (var line in lines ?? [])
        {
            var item = invoice.Items.SingleOrDefault(i => i.Id == line.PurchaseInvoiceItemId);
            if (item is null)
            {
                return Error.NotFound("PUR-4", "Errors.PurchaseReturns.LineNotOnInvoice");
            }

            inputs.Add(new PurchaseReturnLineInput(item.Id, item.ProductId, item.Description, item.ConversionFactor, line.Quantity, line.LocationId));
        }

        return (invoice, inputs);
    }

    public static async Task<Error?> CheckWarehouseAsync(IAppDbContext db, Guid branchId, Guid? warehouseId, CancellationToken cancellationToken) =>
        warehouseId is { } id && !await db.Set<Warehouse>().AnyAsync(w => w.Id == id && w.BranchId == branchId && w.Status == RecordStatus.Active, cancellationToken)
            ? Error.NotFound("WRH-1", "Errors.Warehouses.NotFound")
            : null;
}

[RequiresPermission(Permissions.PurchaseInvoices.View)]
[RequiresModule(ModuleCodes.Purchases)]
public sealed class ListPurchaseReturnsHandler(IAppDbContext db) : IHandler<ListPurchaseReturnsQuery, Result<IReadOnlyList<PurchaseReturnSummary>>>
{
    public async Task<Result<IReadOnlyList<PurchaseReturnSummary>>> HandleAsync(ListPurchaseReturnsQuery request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var status = request.Status;
        var invoiceId = request.InvoiceId;
        var rows = await db.Set<PurchaseReturn>().AsNoTracking()
            .Where(r => (status == null || r.Status == status) && (invoiceId == null || r.PurchaseInvoiceId == invoiceId))
            .OrderByDescending(r => r.CreatedAtUtc).ThenByDescending(r => r.Id)
            .SliceAsync(r => new { r.Id, r.Number, r.PurchaseInvoiceId, r.SupplierId, r.Status, r.ReturnDate, r.Total, Lines = r.Items.Count }, request.Page, cancellationToken);
        var supplierIds = rows.Rows.Select(r => r.SupplierId).Distinct().ToList();
        var invoiceIds = rows.Rows.Select(r => r.PurchaseInvoiceId).Distinct().ToList();
        var suppliers = await db.Set<Supplier>().AsNoTracking().Where(s => supplierIds.Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => s.Name, cancellationToken);
        var numbers = await db.Set<PurchaseInvoice>().AsNoTracking().Where(i => invoiceIds.Contains(i.Id)).ToDictionaryAsync(i => i.Id, i => i.DisplayNumber, cancellationToken);
        return Result.Success(rows.Map(r => new PurchaseReturnSummary(
            r.Id, r.Number, r.PurchaseInvoiceId, numbers.GetValueOrDefault(r.PurchaseInvoiceId), suppliers.GetValueOrDefault(r.SupplierId, string.Empty), r.Status, r.ReturnDate,
            r.Status == PurchaseReturnStatus.Posted ? r.Total.Amount : null, r.Lines)));
    }
}

[RequiresPermission(Permissions.PurchaseInvoices.View)]
[RequiresModule(ModuleCodes.Purchases)]
public sealed class GetPurchaseReturnHandler(IAppDbContext db) : IHandler<GetPurchaseReturnQuery, Result<PurchaseReturnView>>
{
    public async Task<Result<PurchaseReturnView>> HandleAsync(GetPurchaseReturnQuery request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var r = await db.Set<PurchaseReturn>().AsNoTracking().Include(x => x.Items).SingleOrDefaultAsync(x => x.Id == request.Id, cancellationToken);
        if (r is null)
        {
            return Error.NotFound("PUR-4", "Errors.PurchaseReturns.NotFound");
        }

        var supplier = await db.Set<Supplier>().AsNoTracking().Where(s => s.Id == r.SupplierId).Select(s => s.Name).SingleAsync(cancellationToken);
        var number = await db.Set<PurchaseInvoice>().AsNoTracking().Where(i => i.Id == r.PurchaseInvoiceId).Select(i => i.DisplayNumber).SingleAsync(cancellationToken);
        return new PurchaseReturnView(
            r.Id, r.Number, r.PurchaseInvoiceId, number, r.SupplierId, supplier, r.WarehouseId, r.Status, r.ReturnDate, r.Reason, r.Subtotal.Amount, r.TaxTotal.Amount,
            r.Total.Amount, r.CreditApplied.Amount, r.CreditUnapplied.Amount, r.PostedAtUtc,
            [.. r.Items.OrderBy(i => i.LineNo).Select(i => new PurchaseReturnLineView(
                i.Id, i.LineNo, i.PurchaseInvoiceItemId, i.Description, i.Quantity.Value, i.BaseQuantity.Value, i.LocationId, i.TaxType?.ToString(), i.TaxRate,
                i.NetAmount.Amount, i.TaxAmount.Amount, i.LineTotal.Amount))]);
    }
}

[RequiresPermission(Permissions.PurchaseInvoices.View)]
[RequiresModule(ModuleCodes.Purchases)]
public sealed class GetReturnableLinesHandler(IAppDbContext db) : IHandler<GetReturnableLinesQuery, Result<IReadOnlyList<ReturnableLine>>>
{
    public async Task<Result<IReadOnlyList<ReturnableLine>>> HandleAsync(GetReturnableLinesQuery request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var invoice = await db.Set<PurchaseInvoice>().AsNoTracking().Include(i => i.Items).SingleOrDefaultAsync(i => i.Id == request.InvoiceId, cancellationToken);
        if (invoice is null)
        {
            return Error.NotFound("PUR-1", "Errors.PurchaseInvoices.NotFound");
        }

        var units = await db.Set<Unit>().AsNoTracking().ToDictionaryAsync(u => u.Id, u => u.Code, cancellationToken);
        var productIds = invoice.Items.Where(i => i.ProductId is not null).Select(i => i.ProductId!.Value).ToList();
        var tracked = (await db.Set<Product>().AsNoTracking().Where(p => productIds.Contains(p.Id) && p.TrackInventory).Select(p => p.Id).ToListAsync(cancellationToken)).ToHashSet();

        return Result.Success<IReadOnlyList<ReturnableLine>>(
            [.. invoice.Items.OrderBy(i => i.LineNo).Select(i => new ReturnableLine(
                i.Id, i.LineNo, i.ProductId, i.Description, i.UnitId is { } u ? units.GetValueOrDefault(u) : null, i.Quantity.Value,
                Quantity.Of(i.Returnable.Value).ToBase(1m / i.ConversionFactor).Value,
                i.UnitCost.Value, i.ProductId is { } p && tracked.Contains(p)))]);
    }
}

[RequiresPermission(Permissions.PurchaseReturns.Manage)]
[RequiresModule(ModuleCodes.Purchases)]
public sealed class CreatePurchaseReturnHandler(
    IAppDbContext db, IBranchAccess branches, IDocumentNumbers numbers, ITenantContext tenant, IClock clock, IAuditWriter audit)
    : IHandler<CreatePurchaseReturnCommand, Result<Guid>>
{
    public async Task<Result<Guid>> HandleAsync(CreatePurchaseReturnCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var loaded = await PurchaseReturnSupport.LoadAsync(db, branches, request.InvoiceId, request.Lines, trackInvoice: false, cancellationToken);
        if (loaded.IsFailure)
        {
            return loaded.Error;
        }

        var (invoice, inputs) = loaded.Value;
        if (await PurchaseReturnSupport.CheckWarehouseAsync(db, invoice.BranchId, request.WarehouseId, cancellationToken) is { } badWarehouse)
        {
            return badWarehouse;
        }

        var number = await numbers.NextAsync(DocumentType.PurchaseReturn, branchId: null, cancellationToken: cancellationToken);
        var date = request.ReturnDate ?? await InventorySupport.TodayAsync(db, tenant, clock, cancellationToken);
        var created = PurchaseReturn.Create(number, invoice.BranchId, invoice.Id, invoice.SupplierId, request.WarehouseId ?? invoice.WarehouseId, date, request.Reason, inputs);
        if (created.IsFailure)
        {
            return created.Error;
        }

        db.Set<PurchaseReturn>().Add(created.Value);
        audit.Record("PurchaseReturn.Created", nameof(PurchaseReturn), created.Value.Id.ToString(), newValues: new { number, InvoiceId = invoice.Id });
        await db.SaveChangesAsync(cancellationToken);
        return created.Value.Id;
    }
}

[RequiresPermission(Permissions.PurchaseReturns.Manage)]
[RequiresModule(ModuleCodes.Purchases)]
public sealed class RevisePurchaseReturnHandler(IAppDbContext db, IBranchAccess branches, IAuditWriter audit) : IHandler<RevisePurchaseReturnCommand, Result>
{
    public async Task<Result> HandleAsync(RevisePurchaseReturnCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var ret = await db.Set<PurchaseReturn>().Include(r => r.Items).SingleOrDefaultAsync(r => r.Id == request.Id, cancellationToken);
        if (ret is null)
        {
            return Error.NotFound("PUR-4", "Errors.PurchaseReturns.NotFound");
        }

        var loaded = await PurchaseReturnSupport.LoadAsync(db, branches, ret.PurchaseInvoiceId, request.Lines, trackInvoice: false, cancellationToken);
        if (loaded.IsFailure)
        {
            return loaded.Error;
        }

        if (await PurchaseReturnSupport.CheckWarehouseAsync(db, ret.BranchId, request.WarehouseId, cancellationToken) is { } badWarehouse)
        {
            return badWarehouse;
        }

        var revised = ret.Revise(request.WarehouseId, request.ReturnDate, request.Reason, loaded.Value.Inputs);
        if (revised.IsFailure)
        {
            return revised;
        }

        audit.Record("PurchaseReturn.Revised", nameof(PurchaseReturn), ret.Id.ToString());
        await db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}

[RequiresPermission(Permissions.PurchaseReturns.Manage)]
[RequiresModule(ModuleCodes.Purchases)]
public sealed class DeletePurchaseReturnHandler(IAppDbContext db, IAuditWriter audit) : IHandler<DeletePurchaseReturnCommand, Result>
{
    public async Task<Result> HandleAsync(DeletePurchaseReturnCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var ret = await db.Set<PurchaseReturn>().Include(r => r.Items).SingleOrDefaultAsync(r => r.Id == request.Id, cancellationToken);
        if (ret is null)
        {
            return Error.NotFound("PUR-4", "Errors.PurchaseReturns.NotFound");
        }

        var allowed = ret.CanDelete();
        if (allowed.IsFailure)
        {
            return allowed;
        }

        db.Set<PurchaseReturn>().Remove(ret);
        audit.Record("PurchaseReturn.Deleted", nameof(PurchaseReturn), ret.Id.ToString(), new { ret.Number });
        await db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}

[RequiresPermission(Permissions.PurchaseReturns.Post)]
[RequiresModule(ModuleCodes.Purchases)]
public sealed class PostPurchaseReturnHandler(
    IAppDbContext db, ICurrentUser user, IClock clock, IBranchAccess branches, IStockPostingService stock, IAuditWriter audit)
    : IHandler<PostPurchaseReturnCommand, Result>
{
    public async Task<Result> HandleAsync(PostPurchaseReturnCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var ret = await db.Set<PurchaseReturn>().Include(r => r.Items).SingleOrDefaultAsync(r => r.Id == request.Id, cancellationToken);
        if (ret is null)
        {
            return Error.NotFound("PUR-4", "Errors.PurchaseReturns.NotFound");
        }

        if (ret.Status != PurchaseReturnStatus.Draft)
        {
            return Error.BusinessRule("PUR-2", "Errors.PurchaseReturns.AlreadyPosted");
        }

        var loaded = await PurchaseReturnSupport.LoadAsync(
            db, branches, ret.PurchaseInvoiceId,
            [.. ret.Items.Select(i => new PurchaseReturnLine(i.PurchaseInvoiceItemId, i.Quantity.Value, i.LocationId))], trackInvoice: true, cancellationToken);
        if (loaded.IsFailure)
        {
            return loaded.Error;
        }

        var invoice = loaded.Value.Invoice;
        var stocked = await StockedLinesAsync(ret, invoice, cancellationToken);
        if (stocked.IsFailure)
        {
            return stocked.Error;
        }

        // What earlier returns already took off each line, so the last one can take exactly what is left (TAX-9).
        var itemIds = ret.Items.Select(i => i.PurchaseInvoiceItemId).ToList();
        var previous = await (
            from item in db.Set<PurchaseReturnItem>().AsNoTracking()
            join header in db.Set<PurchaseReturn>().AsNoTracking() on item.ReturnId equals header.Id
            where header.Status == PurchaseReturnStatus.Posted && itemIds.Contains(item.PurchaseInvoiceItemId)
            select new { item.PurchaseInvoiceItemId, item.BaseQuantity, item.NetAmount, item.TaxAmount })
            .ToListAsync(cancellationToken);

        var amounts = new List<PurchaseReturnLineAmounts>();
        foreach (var line in ret.Items)
        {
            var original = invoice.Items.Single(i => i.Id == line.PurchaseInvoiceItemId);
            // The invoice was read before this query. If a return posted in between, its quantity is in `previous` but not on the
            // invoice row we hold, so the amounts below would be worked out for goods that are already gone. Stop: the row version
            // would reject this anyway, but only after a zero-value credit note had been built.
            if (previous.Where(p => p.PurchaseInvoiceItemId == original.Id).Sum(p => p.BaseQuantity.Value) != original.ReturnedQuantity.Value)
            {
                return Error.Concurrency("Errors.PurchaseReturns.InvoiceChanged");
            }

            var net = Money.Sum(previous.Where(p => p.PurchaseInvoiceItemId == original.Id).Select(p => p.NetAmount));
            var tax = Money.Sum(previous.Where(p => p.PurchaseInvoiceItemId == original.Id).Select(p => p.TaxAmount));
            var (lineNet, lineTax) = original.ProportionOf(line.BaseQuantity, net, tax);
            amounts.Add(new PurchaseReturnLineAmounts(original.Id, original.TaxType, original.TaxRate, lineNet, lineTax));
        }

        var total = Money.Sum(amounts.Select(a => a.Net + a.Tax));

        // The cap (PUR-4) is enforced here: the invoice row changes, so a second return of the same goods fails on its row version.
        var registered = invoice.RegisterReturn([.. ret.Items.Select(i => (i.PurchaseInvoiceItemId, i.BaseQuantity))], total);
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

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Error.Concurrency("Errors.PurchaseReturns.InvoiceChanged");
        }

        if (stocked.Value.Count > 0)
        {
            var movements = await stock.PostAsync(
                [.. stocked.Value.Select(s => new StockPostingLine(
                    s.Warehouse, s.Item.ProductId!.Value, s.Item.LocationId, StockMovementType.PurchaseReturn, s.Item.BaseQuantity, null,
                    StockReferenceType.PurchaseReturn, ret.Id, s.Item.Id, ret.ReturnDate))],
                cancellationToken);
            if (movements.IsFailure)
            {
                return movements.Error;
            }
        }

        audit.Record("PurchaseReturn.Posted", nameof(PurchaseReturn), ret.Id.ToString(),
            newValues: new { ret.Number, Total = ret.Total.Amount, ret.CreditApplied, ret.CreditUnapplied, StockLines = stocked.Value.Count });
        await db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }

    private async Task<Result<IReadOnlyList<(PurchaseReturnItem Item, Guid Warehouse)>>> StockedLinesAsync(PurchaseReturn ret, PurchaseInvoice invoice, CancellationToken cancellationToken)
    {
        var productIds = ret.Items.Where(i => i.ProductId is not null).Select(i => i.ProductId!.Value).Distinct().ToList();
        var tracked = (await db.Set<Product>().AsNoTracking().Where(p => productIds.Contains(p.Id) && p.TrackInventory).Select(p => p.Id).ToListAsync(cancellationToken)).ToHashSet();

        var lines = new List<(PurchaseReturnItem, Guid)>();
        foreach (var item in ret.Items.Where(i => i.ProductId is { } p && tracked.Contains(p)))
        {
            if (ret.WarehouseId is not { } warehouse)
            {
                return Error.BusinessRule("PUR-3", "Errors.PurchaseReturns.WarehouseRequired");
            }

            lines.Add((item, warehouse));
        }

        if (lines.Count > 0 && await PurchaseReturnSupport.CheckWarehouseAsync(db, invoice.BranchId, ret.WarehouseId, cancellationToken) is { } bad)
        {
            return bad;
        }

        return lines;
    }
}
