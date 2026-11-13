using System.Text.RegularExpressions;
using Bmp.Application.Abstractions;
using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Authorization;
using Bmp.Application.Catalog;
using Bmp.Application.Inventory;
using Bmp.Application.Querying;
using Bmp.Domain.Common;
using Bmp.Domain.Core;
using Bmp.Domain.Inventory;
using Bmp.Domain.Numbering;
using Bmp.Domain.Platform;
using Bmp.Domain.Purchasing;
using Microsoft.EntityFrameworkCore;

namespace Bmp.Application.Purchasing;

/// <summary>
/// A line as the user sends it. A product line names the product and the unit; the cost is per that unit. A line with no product
/// is free text (freight, a service). <c>TaxId</c> defaults to the product's default tax; a free-text line must name one.
/// </summary>
public sealed record PurchaseInvoiceLine(
    Guid? ProductId, string? Description, Guid? UnitId, decimal Quantity, decimal UnitCost, decimal DiscountAmount, Guid? TaxId, Guid? WarehouseId,
    Guid? PurchaseOrderItemId);

public sealed record ListPurchaseInvoicesQuery(PurchaseInvoiceStatus? Status = null, Guid? SupplierId = null, string? Search = null, PageRequest? Page = null)
    : IQuery<Result<IReadOnlyList<PurchaseInvoiceSummary>>>;

public sealed record GetPurchaseInvoiceQuery(Guid Id) : IQuery<Result<PurchaseInvoiceView>>;

public sealed record PurchaseInvoiceSummary(
    Guid Id, string? DisplayNumber, string SupplierInvoiceNumber, Guid SupplierId, string SupplierName, PurchaseInvoiceStatus Status, DateOnly InvoiceDate,
    DateOnly DueDate, decimal? Total, decimal? Balance, int Lines);

public sealed record PurchaseInvoiceView(
    Guid Id, string? DisplayNumber, string SupplierInvoiceNumber, DateOnly SupplierInvoiceDate, Guid BranchId, Guid SupplierId, string SupplierName,
    string? SupplierTaxNumber, Guid? WarehouseId, Guid? PurchaseOrderId, PurchaseInvoiceStatus Status, DateOnly InvoiceDate, DateOnly DueDate, string? Notes,
    bool PricesIncludeTax, decimal Subtotal, decimal DiscountTotal, decimal TaxableTotal, decimal ZeroRatedTotal, decimal ExemptTotal, decimal TaxTotal,
    decimal Total, decimal PaidAmount, decimal CreditedAmount, decimal Balance, DateTime? PostedAtUtc, IReadOnlyList<PurchaseInvoiceLineView> Lines);

public sealed record PurchaseInvoiceLineView(
    Guid Id, int LineNo, Guid? ProductId, string Description, Guid? UnitId, string? UnitCode, decimal Quantity, decimal BaseQuantity, decimal UnitCost,
    decimal DiscountAmount, Guid? TaxId, TaxType? TaxType, decimal? TaxRate, decimal NetAmount, decimal TaxAmount, decimal LineTotal, Guid? WarehouseId,
    Guid? PurchaseOrderItemId, decimal ReturnedBaseQuantity);

/// <summary>PUR-1: a Draft. Dates default to today; the due date to the supplier's payment terms (INV-11).</summary>
public sealed record CreatePurchaseInvoiceCommand(
    Guid BranchId, Guid SupplierId, string SupplierInvoiceNumber, DateOnly? SupplierInvoiceDate, DateOnly? InvoiceDate, DateOnly? DueDate, Guid? WarehouseId,
    Guid? PurchaseOrderId, string? Notes, IReadOnlyList<PurchaseInvoiceLine> Lines) : ICommand<Result<Guid>>;

public sealed record RevisePurchaseInvoiceCommand(
    Guid Id, string SupplierInvoiceNumber, DateOnly SupplierInvoiceDate, DateOnly InvoiceDate, DateOnly DueDate, Guid? WarehouseId, Guid? PurchaseOrderId,
    string? Notes, IReadOnlyList<PurchaseInvoiceLine> Lines) : ICommand<Result>;

public sealed record DeletePurchaseInvoiceCommand(Guid Id) : ICommand<Result>;

/// <summary>PUR-3: validate, number (gapless), snapshot the taxes, receive the stock, update the order, audit: one transaction.</summary>
public sealed record PostPurchaseInvoiceCommand(Guid Id) : ICommand<Result>;

internal static partial class PurchaseInvoiceSupport
{
    [GeneratedRegex(@"(\d+)$")]
    private static partial Regex TrailingNumber();

    /// <summary>The counter value inside a formatted number such as <c>PINV-000042</c>.</summary>
    public static long CounterOf(string displayNumber) =>
        TrailingNumber().Match(displayNumber) is { Success: true } m && long.TryParse(m.Value, out var n) ? n : throw new InvalidOperationException($"No counter in '{displayNumber}'.");

    /// <summary>Product lines get the unit factor from the product (MST-5), its name as the description and its default tax when none is given.</summary>
    public static async Task<Result<(IReadOnlyList<PurchaseInvoiceLineInput> Inputs, IReadOnlyDictionary<Guid, string> Names)>> ToInputsAsync(
        IAppDbContext db, IReadOnlyList<PurchaseInvoiceLine> lines, CancellationToken cancellationToken)
    {
        if (lines is null || lines.Count == 0)
        {
            return Error.Validation("PUR-1", "Errors.Validation", new Dictionary<string, string[]> { ["Lines"] = ["Errors.PurchaseInvoices.NoLines"] });
        }

        var productIds = lines.Where(l => l.ProductId is not null).Select(l => l.ProductId!.Value).Distinct().ToList();
        var products = await db.Set<Product>().AsNoTracking().Where(p => productIds.Contains(p.Id))
            .Select(p => new { p.Id, p.Name, p.TaxId, p.Status })
            .ToDictionaryAsync(p => p.Id, cancellationToken);
        var units = await db.Set<ProductUnit>().AsNoTracking().Where(u => productIds.Contains(u.ProductId))
            .Select(u => new { u.ProductId, u.UnitId, u.ConversionFactor })
            .ToListAsync(cancellationToken);

        var taxIds = lines.Where(l => l.TaxId is not null).Select(l => l.TaxId!.Value).Distinct().ToList();
        var knownTaxes = await db.Set<Tax>().AsNoTracking().Where(t => taxIds.Contains(t.Id) && t.Status == RecordStatus.Active).Select(t => t.Id).ToListAsync(cancellationToken);
        if (taxIds.Except(knownTaxes).Any())
        {
            return Error.NotFound("TAX-1", "Errors.Taxes.NotFound");
        }

        var inputs = new List<PurchaseInvoiceLineInput>();
        foreach (var line in lines)
        {
            if (line.ProductId is not { } productId)
            {
                inputs.Add(new PurchaseInvoiceLineInput(null, line.Description, null, 1m, line.Quantity, line.UnitCost, line.DiscountAmount, line.TaxId, line.WarehouseId, line.PurchaseOrderItemId));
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

            inputs.Add(new PurchaseInvoiceLineInput(
                productId, line.Description, unit.UnitId, unit.ConversionFactor, line.Quantity, line.UnitCost, line.DiscountAmount,
                line.TaxId ?? product.TaxId, line.WarehouseId, line.PurchaseOrderItemId));
        }

        return (inputs, products.ToDictionary(p => p.Key, p => p.Value.Name));
    }

    public static void DescribeProductLines(PurchaseInvoice invoice, IReadOnlyDictionary<Guid, string> names)
    {
        foreach (var item in invoice.Items.Where(i => i.ProductId is not null && string.IsNullOrWhiteSpace(i.Description)))
        {
            item.DescribeAs(names[item.ProductId!.Value]);
        }
    }

    /// <summary>PUR-5: one supplier cannot give the same invoice number twice.</summary>
    public static async Task<Error?> CheckSupplierInvoiceNumberAsync(IAppDbContext db, Guid supplierId, string number, Guid? exceptInvoiceId, CancellationToken cancellationToken)
    {
        var clean = number.Trim();
        return await db.Set<PurchaseInvoice>().AnyAsync(i => i.SupplierId == supplierId && i.SupplierInvoiceNumber == clean && i.Id != exceptInvoiceId, cancellationToken)
            ? Error.Conflict("PUR-5", "Errors.PurchaseInvoices.SupplierInvoiceNumberTaken")
            : null;
    }

    /// <summary>The order the invoice receives against must be the same supplier's (PUR-3).</summary>
    public static async Task<Error?> CheckOrderAsync(IAppDbContext db, Guid? orderId, Guid supplierId, IReadOnlyList<PurchaseInvoiceLineInput> lines, CancellationToken cancellationToken)
    {
        if (orderId is null)
        {
            return lines.Any(l => l.PurchaseOrderItemId is not null)
                ? Error.Validation("PUR-3", "Errors.Validation", new Dictionary<string, string[]> { ["PurchaseOrderId"] = ["Errors.PurchaseInvoices.OrderRequiredForLink"] })
                : null;
        }

        var order = await db.Set<PurchaseOrder>().AsNoTracking().Include(o => o.Items).SingleOrDefaultAsync(o => o.Id == orderId, cancellationToken);
        if (order is null)
        {
            return Error.NotFound("PUR-1", "Errors.PurchaseOrders.NotFound");
        }

        if (order.SupplierId != supplierId)
        {
            return Error.BusinessRule("PUR-3", "Errors.PurchaseInvoices.OrderOfAnotherSupplier");
        }

        foreach (var line in lines.Where(l => l.PurchaseOrderItemId is not null))
        {
            var item = order.Items.SingleOrDefault(i => i.Id == line.PurchaseOrderItemId);
            if (item is null || item.ProductId != line.ProductId)
            {
                return Error.BusinessRule("PUR-3", "Errors.PurchaseInvoices.OrderLineMismatch");
            }
        }

        return null;
    }
}

[RequiresPermission(Permissions.PurchaseInvoices.View)]
[RequiresModule(ModuleCodes.Purchases)]
public sealed class ListPurchaseInvoicesHandler(IAppDbContext db) : IHandler<ListPurchaseInvoicesQuery, Result<IReadOnlyList<PurchaseInvoiceSummary>>>
{
    public async Task<Result<IReadOnlyList<PurchaseInvoiceSummary>>> HandleAsync(ListPurchaseInvoicesQuery request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var status = request.Status;
        var supplier = request.SupplierId;
        var term = string.IsNullOrWhiteSpace(request.Search) ? null : request.Search.Trim();
        var rows = await db.Set<PurchaseInvoice>().AsNoTracking()
            .Where(i => (status == null || i.Status == status) && (supplier == null || i.SupplierId == supplier)
                && (term == null || i.SupplierInvoiceNumber.Contains(term) || (i.DisplayNumber != null && i.DisplayNumber.Contains(term))))
            .OrderByDescending(i => i.CreatedAtUtc).ThenByDescending(i => i.Id)
            .SliceAsync(
                i => new { i.Id, i.DisplayNumber, i.SupplierInvoiceNumber, i.SupplierId, i.Status, i.InvoiceDate, i.DueDate, i.Total, i.PaidAmount, i.CreditedAmount, Lines = i.Items.Count },
                request.Page, cancellationToken);
        var supplierIds = rows.Rows.Select(r => r.SupplierId).Distinct().ToList();
        var suppliers = await db.Set<Supplier>().AsNoTracking().Where(s => supplierIds.Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => s.Name, cancellationToken);

        return Result.Success(rows.Map(i => new PurchaseInvoiceSummary(
            i.Id, i.DisplayNumber, i.SupplierInvoiceNumber, i.SupplierId, suppliers.GetValueOrDefault(i.SupplierId, string.Empty), i.Status, i.InvoiceDate, i.DueDate,
            i.Status == PurchaseInvoiceStatus.Posted ? i.Total.Amount : null,
            i.Status == PurchaseInvoiceStatus.Posted ? (i.Total - i.PaidAmount - i.CreditedAmount).Amount : null, i.Lines)));
    }
}

[RequiresPermission(Permissions.PurchaseInvoices.View)]
[RequiresModule(ModuleCodes.Purchases)]
public sealed class GetPurchaseInvoiceHandler(IAppDbContext db) : IHandler<GetPurchaseInvoiceQuery, Result<PurchaseInvoiceView>>
{
    public async Task<Result<PurchaseInvoiceView>> HandleAsync(GetPurchaseInvoiceQuery request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var i = await db.Set<PurchaseInvoice>().AsNoTracking().Include(x => x.Items).SingleOrDefaultAsync(x => x.Id == request.Id, cancellationToken);
        if (i is null)
        {
            return Error.NotFound("PUR-1", "Errors.PurchaseInvoices.NotFound");
        }

        var supplier = i.SupplierName ?? await db.Set<Supplier>().AsNoTracking().Where(s => s.Id == i.SupplierId).Select(s => s.Name).SingleAsync(cancellationToken);
        var units = await db.Set<Unit>().AsNoTracking().ToDictionaryAsync(u => u.Id, u => u.Code, cancellationToken);

        return new PurchaseInvoiceView(
            i.Id, i.DisplayNumber, i.SupplierInvoiceNumber, i.SupplierInvoiceDate, i.BranchId, i.SupplierId, supplier, i.SupplierTaxNumber, i.WarehouseId,
            i.PurchaseOrderId, i.Status, i.InvoiceDate, i.DueDate, i.Notes, i.PricesIncludeTax, i.Subtotal.Amount, i.DiscountTotal.Amount, i.TaxableTotal.Amount,
            i.ZeroRatedTotal.Amount, i.ExemptTotal.Amount, i.TaxTotal.Amount, i.Total.Amount, i.PaidAmount.Amount, i.CreditedAmount.Amount, i.Balance.Amount, i.PostedAtUtc,
            [.. i.Items.OrderBy(l => l.LineNo).Select(l => new PurchaseInvoiceLineView(
                l.Id, l.LineNo, l.ProductId, l.Description, l.UnitId, l.UnitId is { } u ? units.GetValueOrDefault(u) : null, l.Quantity.Value, l.BaseQuantity.Value,
                l.UnitCost.Value, l.DiscountAmount.Amount, l.TaxId, l.TaxType, l.TaxRate, l.NetAmount.Amount, l.TaxAmount.Amount, l.LineTotal.Amount, l.WarehouseId,
                l.PurchaseOrderItemId, l.ReturnedQuantity.Value))]);
    }
}

[RequiresPermission(Permissions.PurchaseInvoices.Manage)]
[RequiresModule(ModuleCodes.Purchases)]
public sealed class CreatePurchaseInvoiceHandler(
    IAppDbContext db, IBranchAccess branches, ITenantContext tenant, IClock clock, IAuditWriter audit) : IHandler<CreatePurchaseInvoiceCommand, Result<Guid>>
{
    public async Task<Result<Guid>> HandleAsync(CreatePurchaseInvoiceCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var invalid = await PurchasingSupport.CheckBranchAndWarehouseAsync(db, branches, request.BranchId, request.WarehouseId, cancellationToken)
            ?? await PurchasingSupport.CheckSupplierAsync(db, request.SupplierId, cancellationToken);
        if (invalid is not null)
        {
            return invalid;
        }

        var inputs = await PurchaseInvoiceSupport.ToInputsAsync(db, request.Lines, cancellationToken);
        if (inputs.IsFailure)
        {
            return inputs.Error;
        }

        invalid = await PurchaseInvoiceSupport.CheckSupplierInvoiceNumberAsync(db, request.SupplierId, request.SupplierInvoiceNumber ?? string.Empty, null, cancellationToken)
            ?? await PurchaseInvoiceSupport.CheckOrderAsync(db, request.PurchaseOrderId, request.SupplierId, inputs.Value.Inputs, cancellationToken);
        if (invalid is not null)
        {
            return invalid;
        }

        var today = await InventorySupport.TodayAsync(db, tenant, clock, cancellationToken);
        var invoiceDate = request.InvoiceDate ?? today;
        var terms = await db.Set<Supplier>().AsNoTracking().Where(s => s.Id == request.SupplierId).Select(s => s.PaymentTermDays).SingleAsync(cancellationToken)
            ?? await db.Set<ActivitySettings>().AsNoTracking().Select(s => s.DefaultPaymentTermDays).SingleOrDefaultAsync(cancellationToken);
        var dueDate = request.DueDate ?? invoiceDate.AddDays(terms);

        var created = PurchaseInvoice.Create(
            request.BranchId, request.SupplierId, request.SupplierInvoiceNumber ?? string.Empty, request.SupplierInvoiceDate ?? invoiceDate, invoiceDate, dueDate, request.WarehouseId,
            request.PurchaseOrderId, request.Notes, inputs.Value.Inputs);
        if (created.IsFailure)
        {
            return created.Error;
        }

        PurchaseInvoiceSupport.DescribeProductLines(created.Value, inputs.Value.Names);
        db.Set<PurchaseInvoice>().Add(created.Value);
        audit.Record("PurchaseInvoice.Created", nameof(PurchaseInvoice), created.Value.Id.ToString(),
            newValues: new { request.SupplierId, created.Value.SupplierInvoiceNumber });
        await db.SaveChangesAsync(cancellationToken);
        return created.Value.Id;
    }
}

[RequiresPermission(Permissions.PurchaseInvoices.Manage)]
[RequiresModule(ModuleCodes.Purchases)]
public sealed class RevisePurchaseInvoiceHandler(IAppDbContext db, IBranchAccess branches, IAuditWriter audit) : IHandler<RevisePurchaseInvoiceCommand, Result>
{
    public async Task<Result> HandleAsync(RevisePurchaseInvoiceCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var invoice = await db.Set<PurchaseInvoice>().Include(i => i.Items).SingleOrDefaultAsync(i => i.Id == request.Id, cancellationToken);
        if (invoice is null)
        {
            return Error.NotFound("PUR-1", "Errors.PurchaseInvoices.NotFound");
        }

        var inputs = await PurchaseInvoiceSupport.ToInputsAsync(db, request.Lines, cancellationToken);
        if (inputs.IsFailure)
        {
            return inputs.Error;
        }

        var invalid = await PurchasingSupport.CheckBranchAndWarehouseAsync(db, branches, invoice.BranchId, request.WarehouseId, cancellationToken)
            ?? await PurchaseInvoiceSupport.CheckSupplierInvoiceNumberAsync(db, invoice.SupplierId, request.SupplierInvoiceNumber ?? string.Empty, invoice.Id, cancellationToken)
            ?? await PurchaseInvoiceSupport.CheckOrderAsync(db, request.PurchaseOrderId, invoice.SupplierId, inputs.Value.Inputs, cancellationToken);
        if (invalid is not null)
        {
            return invalid;
        }

        var revised = invoice.Revise(
            request.SupplierInvoiceNumber ?? string.Empty, request.SupplierInvoiceDate, request.InvoiceDate, request.DueDate, request.WarehouseId, request.PurchaseOrderId,
            request.Notes, inputs.Value.Inputs);
        if (revised.IsFailure)
        {
            return revised;
        }

        PurchaseInvoiceSupport.DescribeProductLines(invoice, inputs.Value.Names);
        audit.Record("PurchaseInvoice.Revised", nameof(PurchaseInvoice), invoice.Id.ToString());
        await db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}

[RequiresPermission(Permissions.PurchaseInvoices.Manage)]
[RequiresModule(ModuleCodes.Purchases)]
public sealed class DeletePurchaseInvoiceHandler(IAppDbContext db, IAuditWriter audit) : IHandler<DeletePurchaseInvoiceCommand, Result>
{
    public async Task<Result> HandleAsync(DeletePurchaseInvoiceCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var invoice = await db.Set<PurchaseInvoice>().Include(i => i.Items).SingleOrDefaultAsync(i => i.Id == request.Id, cancellationToken);
        if (invoice is null)
        {
            return Error.NotFound("PUR-1", "Errors.PurchaseInvoices.NotFound");
        }

        var allowed = invoice.CanDelete();
        if (allowed.IsFailure)
        {
            return allowed;
        }

        db.Set<PurchaseInvoice>().Remove(invoice);
        audit.Record("PurchaseInvoice.Deleted", nameof(PurchaseInvoice), invoice.Id.ToString(), new { invoice.SupplierInvoiceNumber });
        await db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}

[RequiresPermission(Permissions.PurchaseInvoices.Post)]
[RequiresModule(ModuleCodes.Purchases)]
public sealed class PostPurchaseInvoiceHandler(
    IAppDbContext db, ICurrentUser user, IClock clock, IBranchAccess branches, IDocumentNumbers numbers, ITaxRateResolver taxRates,
    IStockPostingService stock, IAuditWriter audit) : IHandler<PostPurchaseInvoiceCommand, Result>
{
    public async Task<Result> HandleAsync(PostPurchaseInvoiceCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var invoice = await db.Set<PurchaseInvoice>().Include(i => i.Items).SingleOrDefaultAsync(i => i.Id == request.Id, cancellationToken);
        if (invoice is null)
        {
            return Error.NotFound("PUR-1", "Errors.PurchaseInvoices.NotFound");
        }

        if (invoice.Status != PurchaseInvoiceStatus.Draft)
        {
            return Error.BusinessRule("PUR-2", "Errors.PurchaseInvoices.AlreadyPosted");
        }

        if (!await branches.CanAccessAsync(invoice.BranchId, cancellationToken))
        {
            return Error.Forbidden("BRN-3", "Errors.Branches.NoAccess");
        }

        // 1. Validate everything that can be checked before a number is spent.
        var supplier = await db.Set<Supplier>().AsNoTracking().SingleAsync(s => s.Id == invoice.SupplierId, cancellationToken);
        if (!supplier.IsActive)
        {
            return Error.BusinessRule("MST-1", "Errors.Suppliers.Inactive");
        }

        var stocked = await StockedLinesAsync(invoice, cancellationToken);
        if (stocked.IsFailure)
        {
            return stocked.Error;
        }

        var linkCheck = await PurchaseInvoiceSupport.CheckOrderAsync(
            db, invoice.PurchaseOrderId, invoice.SupplierId,
            [.. invoice.Items.Select(i => new PurchaseInvoiceLineInput(i.ProductId, i.Description, i.UnitId, i.ConversionFactor, i.Quantity.Value, i.UnitCost.Value, i.DiscountAmount.Amount, i.TaxId, i.WarehouseId, i.PurchaseOrderItemId))],
            cancellationToken);
        if (linkCheck is not null)
        {
            return linkCheck;
        }

        var taxes = await ResolveTaxesAsync(invoice, cancellationToken);
        if (taxes.IsFailure)
        {
            return taxes.Error;
        }

        // 2. The number is allocated last among the checks: a failure above consumes none (INV-3, NUM-2).
        var displayNumber = await numbers.NextAsync(DocumentType.PurchaseInvoice, invoice.BranchId, invoice.Series, cancellationToken: cancellationToken);
        var settings = await db.Set<ActivitySettings>().AsNoTracking().SingleAsync(cancellationToken);

        // 3. Snapshot: taxes and supplier details are copied onto the document and never recomputed (E-8).
        var posted = invoice.Post(
            new PurchaseInvoicePostContext(
                PurchaseInvoiceSupport.CounterOf(displayNumber), displayNumber, supplier.Name, supplier.TaxNumber,
                string.Join(", ", new[] { supplier.AddressLine, supplier.City }.Where(s => !string.IsNullOrWhiteSpace(s))),
                settings.PricesIncludeTax, taxes.Value),
            user.UserId, clock.UtcNow.UtcDateTime);
        if (posted.IsFailure)
        {
            return posted;
        }

        // 4. Stock in, at what each base unit cost net of discount and tax (STK-7, PUR-3).
        if (stocked.Value.Count > 0)
        {
            var movements = await stock.PostAsync(
                [.. stocked.Value.Select(s => new StockPostingLine(
                    s.Warehouse, s.Item.ProductId!.Value, null, StockMovementType.PurchaseReceipt, s.Item.BaseQuantity, s.Item.StockUnitCost,
                    StockReferenceType.PurchaseInvoice, invoice.Id, s.Item.Id, invoice.InvoiceDate))],
                cancellationToken);
            if (movements.IsFailure)
            {
                return movements.Error;
            }
        }

        // 5. The order learns what arrived (PUR-3).
        var received = await ReceiveAgainstOrderAsync(invoice, cancellationToken);
        if (received.IsFailure)
        {
            return received;
        }

        audit.Record("PurchaseInvoice.Posted", nameof(PurchaseInvoice), invoice.Id.ToString(),
            newValues: new { invoice.DisplayNumber, invoice.SupplierInvoiceNumber, Total = invoice.Total.Amount, StockLines = stocked.Value.Count });
        await db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }

    /// <summary>Each stocked line needs an active warehouse in the invoice's branch (the line's own, else the invoice's).</summary>
    private async Task<Result<IReadOnlyList<(PurchaseInvoiceItem Item, Guid Warehouse)>>> StockedLinesAsync(PurchaseInvoice invoice, CancellationToken cancellationToken)
    {
        var productIds = invoice.Items.Where(i => i.ProductId is not null).Select(i => i.ProductId!.Value).Distinct().ToList();
        var tracked = (await db.Set<Product>().AsNoTracking().Where(p => productIds.Contains(p.Id) && p.TrackInventory).Select(p => p.Id).ToListAsync(cancellationToken)).ToHashSet();
        var warehouses = (await db.Set<Warehouse>().AsNoTracking().Where(w => w.BranchId == invoice.BranchId && w.Status == RecordStatus.Active).Select(w => w.Id).ToListAsync(cancellationToken)).ToHashSet();

        var lines = new List<(PurchaseInvoiceItem, Guid)>();
        foreach (var item in invoice.Items.Where(i => i.ProductId is { } p && tracked.Contains(p)))
        {
            var warehouse = item.WarehouseId ?? invoice.WarehouseId;
            if (warehouse is null)
            {
                return Error.BusinessRule("PUR-3", "Errors.PurchaseInvoices.WarehouseRequired");
            }

            if (!warehouses.Contains(warehouse.Value))
            {
                return Error.NotFound("WRH-1", "Errors.Warehouses.NotFound");
            }

            lines.Add((item, warehouse.Value));
        }

        return lines;
    }

    private async Task<Result<IReadOnlyDictionary<Guid, ResolvedTaxRate>>> ResolveTaxesAsync(PurchaseInvoice invoice, CancellationToken cancellationToken)
    {
        var resolved = new Dictionary<Guid, ResolvedTaxRate>();
        var ids = invoice.Items.Where(i => i.TaxId is not null).Select(i => i.TaxId!.Value).Distinct().ToList();
        var active = (await db.Set<Tax>().AsNoTracking().Where(t => ids.Contains(t.Id) && t.Status == RecordStatus.Active).Select(t => t.Id).ToListAsync(cancellationToken)).ToHashSet();

        foreach (var id in ids)
        {
            if (!active.Contains(id))
            {
                return Error.BusinessRule("TAX-8", "Errors.PurchaseInvoices.TaxInactive"); // a switched-off tax takes no new documents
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

    private async Task<Result> ReceiveAgainstOrderAsync(PurchaseInvoice invoice, CancellationToken cancellationToken)
    {
        if (invoice.PurchaseOrderId is not { } orderId)
        {
            return Result.Success();
        }

        var linked = invoice.Items.Where(i => i.PurchaseOrderItemId is not null).ToList();
        if (linked.Count == 0)
        {
            return Result.Success();
        }

        var order = await db.Set<PurchaseOrder>().Include(o => o.Items).SingleAsync(o => o.Id == orderId, cancellationToken);
        foreach (var line in linked)
        {
            var received = order.Receive(line.PurchaseOrderItemId!.Value, line.BaseQuantity);
            if (received.IsFailure)
            {
                return received;
            }
        }

        return Result.Success();
    }
}
