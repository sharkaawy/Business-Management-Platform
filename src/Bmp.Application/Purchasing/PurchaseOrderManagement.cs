using Bmp.Application.Abstractions;
using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Authorization;
using Bmp.Application.Inventory;
using Bmp.Application.Querying;
using Bmp.Domain.Common;
using Bmp.Domain.Core;
using Bmp.Domain.Numbering;
using Bmp.Domain.Purchasing;
using Microsoft.EntityFrameworkCore;

namespace Bmp.Application.Purchasing;

/// <summary>A purchase line as the user sends it. <c>UnitCost</c> is per document unit.</summary>
public sealed record PurchaseLine(Guid ProductId, Guid UnitId, decimal Quantity, decimal UnitCost);

public sealed record ListPurchaseOrdersQuery(PurchaseOrderStatus? Status = null, Guid? SupplierId = null, PageRequest? Page = null) : IQuery<Result<IReadOnlyList<PurchaseOrderSummary>>>;

public sealed record GetPurchaseOrderQuery(Guid Id) : IQuery<Result<PurchaseOrderView>>;

public sealed record PurchaseOrderSummary(
    Guid Id, string Number, Guid SupplierId, string SupplierName, PurchaseOrderStatus Status, DateOnly OrderDate, DateOnly? ExpectedDate, decimal Subtotal, int Lines);

public sealed record PurchaseOrderView(
    Guid Id, string Number, Guid BranchId, Guid SupplierId, string SupplierName, Guid? WarehouseId, PurchaseOrderStatus Status, DateOnly OrderDate,
    DateOnly? ExpectedDate, string? Notes, decimal Subtotal, Guid CreatedBy, Guid? ApprovedBy, DateTime? ApprovedAtUtc, IReadOnlyList<PurchaseOrderLineView> Lines);

/// <summary>Quantities with <c>Base</c> in the name are in the base unit; the others in the line's unit.</summary>
public sealed record PurchaseOrderLineView(
    Guid Id, int LineNo, Guid ProductId, string ProductName, Guid UnitId, string UnitCode, decimal Quantity, decimal BaseQuantity, decimal UnitCost,
    decimal LineAmount, decimal ReceivedBaseQuantity);

/// <summary>PUR-1: a Draft. The warehouse is optional; when given it must be in the branch. <c>OrderDate</c> defaults to today.</summary>
public sealed record CreatePurchaseOrderCommand(
    Guid BranchId, Guid SupplierId, Guid? WarehouseId, DateOnly? OrderDate, DateOnly? ExpectedDate, string? Notes, IReadOnlyList<PurchaseLine> Lines)
    : ICommand<Result<Guid>>;

public sealed record RevisePurchaseOrderCommand(
    Guid Id, Guid? WarehouseId, DateOnly OrderDate, DateOnly? ExpectedDate, string? Notes, IReadOnlyList<PurchaseLine> Lines) : ICommand<Result>;

public sealed record ApprovePurchaseOrderCommand(Guid Id) : ICommand<Result>;

public sealed record CancelPurchaseOrderCommand(Guid Id) : ICommand<Result>;

public sealed record ClosePurchaseOrderCommand(Guid Id) : ICommand<Result>;

internal static class PurchasingSupport
{
    /// <summary>The factor of each line's unit (MST-5). Purchases may list products that do not track stock (services, supplies).</summary>
    public static async Task<Result<IReadOnlyList<PurchaseOrderLineInput>>> ToOrderLinesAsync(
        IAppDbContext db, IReadOnlyList<PurchaseLine> lines, CancellationToken cancellationToken)
    {
        if (lines is null || lines.Count == 0)
        {
            return Error.Validation("PUR-1", "Errors.Validation", new Dictionary<string, string[]> { ["Lines"] = ["Errors.PurchaseOrders.NoLines"] });
        }

        var factors = await InventorySupport.ResolveFactorsAsync(
            db, lines.Select(l => new StockLineInput(l.ProductId, null, l.UnitId, l.Quantity, null, null)), cancellationToken, requireTracked: false);
        if (factors.IsFailure)
        {
            return factors.Error;
        }

        return Result.Success<IReadOnlyList<PurchaseOrderLineInput>>(
            [.. lines.Select(l => new PurchaseOrderLineInput(l.ProductId, l.UnitId, factors.Value[(l.ProductId, l.UnitId)], l.Quantity, l.UnitCost))]);
    }

    public static async Task<Error?> CheckSupplierAsync(IAppDbContext db, Guid supplierId, CancellationToken cancellationToken)
    {
        var status = await db.Set<Supplier>().AsNoTracking().Where(s => s.Id == supplierId).Select(s => (RecordStatus?)s.Status).SingleOrDefaultAsync(cancellationToken);
        return status switch
        {
            null => Error.NotFound("MST-1", "Errors.Suppliers.NotFound"),
            RecordStatus.Active => null,
            _ => Error.BusinessRule("MST-1", "Errors.Suppliers.Inactive"),
        };
    }

    /// <summary>The branch must exist and be open to the member; a warehouse, if named, must be in it and active (BRN-6).</summary>
    public static async Task<Error?> CheckBranchAndWarehouseAsync(
        IAppDbContext db, IBranchAccess branches, Guid branchId, Guid? warehouseId, CancellationToken cancellationToken)
    {
        if (!await db.Set<Branch>().AnyAsync(b => b.Id == branchId && b.Status == RecordStatus.Active, cancellationToken))
        {
            return Error.NotFound("BRN-2", "Errors.Branches.NotFound");
        }

        if (!await branches.CanAccessAsync(branchId, cancellationToken))
        {
            return Error.Forbidden("BRN-3", "Errors.Branches.NoAccess");
        }

        if (warehouseId is { } id && !await db.Set<Warehouse>().AnyAsync(w => w.Id == id && w.BranchId == branchId && w.Status == RecordStatus.Active, cancellationToken))
        {
            return Error.NotFound("WRH-1", "Errors.Warehouses.NotFound");
        }

        return null;
    }
}

[RequiresPermission(Permissions.PurchaseOrders.View)]
[RequiresModule(ModuleCodes.Purchases)]
public sealed class ListPurchaseOrdersHandler(IAppDbContext db) : IHandler<ListPurchaseOrdersQuery, Result<IReadOnlyList<PurchaseOrderSummary>>>
{
    public async Task<Result<IReadOnlyList<PurchaseOrderSummary>>> HandleAsync(ListPurchaseOrdersQuery request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var status = request.Status;
        var supplier = request.SupplierId;
        var rows = await db.Set<PurchaseOrder>().AsNoTracking()
            .Where(o => (status == null || o.Status == status) && (supplier == null || o.SupplierId == supplier))
            .OrderByDescending(o => o.CreatedAtUtc).ThenByDescending(o => o.Id)
            .SliceAsync(o => new { o.Id, o.Number, o.SupplierId, o.Status, o.OrderDate, o.ExpectedDate, o.Subtotal, Lines = o.Items.Count }, request.Page, cancellationToken);
        var supplierIds = rows.Rows.Select(r => r.SupplierId).Distinct().ToList();
        var suppliers = await db.Set<Supplier>().AsNoTracking().Where(s => supplierIds.Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => s.Name, cancellationToken);
        return Result.Success(rows.Map(o => new PurchaseOrderSummary(o.Id, o.Number, o.SupplierId, suppliers.GetValueOrDefault(o.SupplierId, string.Empty), o.Status, o.OrderDate, o.ExpectedDate, o.Subtotal.Amount, o.Lines)));
    }
}

[RequiresPermission(Permissions.PurchaseOrders.View)]
[RequiresModule(ModuleCodes.Purchases)]
public sealed class GetPurchaseOrderHandler(IAppDbContext db) : IHandler<GetPurchaseOrderQuery, Result<PurchaseOrderView>>
{
    public async Task<Result<PurchaseOrderView>> HandleAsync(GetPurchaseOrderQuery request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var order = await db.Set<PurchaseOrder>().AsNoTracking().Include(o => o.Items).SingleOrDefaultAsync(o => o.Id == request.Id, cancellationToken);
        if (order is null)
        {
            return Error.NotFound("PUR-1", "Errors.PurchaseOrders.NotFound");
        }

        var supplier = await db.Set<Supplier>().AsNoTracking().Where(s => s.Id == order.SupplierId).Select(s => s.Name).SingleAsync(cancellationToken);
        var productIds = order.Items.Select(i => i.ProductId).ToList();
        var products = await db.Set<Product>().AsNoTracking().Where(p => productIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.Name, cancellationToken);
        var units = await db.Set<Unit>().AsNoTracking().ToDictionaryAsync(u => u.Id, u => u.Code, cancellationToken);

        return new PurchaseOrderView(
            order.Id, order.Number, order.BranchId, order.SupplierId, supplier, order.WarehouseId, order.Status, order.OrderDate, order.ExpectedDate, order.Notes,
            order.Subtotal.Amount, order.CreatedBy, order.ApprovedBy, order.ApprovedAtUtc,
            [.. order.Items.OrderBy(i => i.LineNo).Select(i => new PurchaseOrderLineView(
                i.Id, i.LineNo, i.ProductId, products.GetValueOrDefault(i.ProductId, string.Empty), i.UnitId, units.GetValueOrDefault(i.UnitId, string.Empty),
                i.Quantity.Value, i.BaseQuantity.Value, i.UnitCost.Value, i.LineAmount.Amount, i.ReceivedQuantity.Value))]);
    }
}

[RequiresPermission(Permissions.PurchaseOrders.Manage)]
[RequiresModule(ModuleCodes.Purchases)]
public sealed class CreatePurchaseOrderHandler(
    IAppDbContext db, IBranchAccess branches, IDocumentNumbers numbers, ITenantContext tenant, IClock clock, IAuditWriter audit)
    : IHandler<CreatePurchaseOrderCommand, Result<Guid>>
{
    public async Task<Result<Guid>> HandleAsync(CreatePurchaseOrderCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var invalid = await PurchasingSupport.CheckBranchAndWarehouseAsync(db, branches, request.BranchId, request.WarehouseId, cancellationToken)
            ?? await PurchasingSupport.CheckSupplierAsync(db, request.SupplierId, cancellationToken);
        if (invalid is not null)
        {
            return invalid;
        }

        var lines = await PurchasingSupport.ToOrderLinesAsync(db, request.Lines, cancellationToken);
        if (lines.IsFailure)
        {
            return lines.Error;
        }

        var date = request.OrderDate ?? await InventorySupport.TodayAsync(db, tenant, clock, cancellationToken);
        var number = await numbers.NextAsync(DocumentType.PurchaseOrder, branchId: null, cancellationToken: cancellationToken);
        var created = PurchaseOrder.Create(number, request.BranchId, request.SupplierId, request.WarehouseId, date, request.ExpectedDate, request.Notes, lines.Value);
        if (created.IsFailure)
        {
            return created.Error;
        }

        db.Set<PurchaseOrder>().Add(created.Value);
        audit.Record("PurchaseOrder.Created", nameof(PurchaseOrder), created.Value.Id.ToString(), newValues: new { number, request.SupplierId, Total = created.Value.Subtotal.Amount });
        await db.SaveChangesAsync(cancellationToken);
        return created.Value.Id;
    }
}

[RequiresPermission(Permissions.PurchaseOrders.Manage)]
[RequiresModule(ModuleCodes.Purchases)]
public sealed class RevisePurchaseOrderHandler(IAppDbContext db, IBranchAccess branches, IAuditWriter audit) : IHandler<RevisePurchaseOrderCommand, Result>
{
    public async Task<Result> HandleAsync(RevisePurchaseOrderCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var order = await db.Set<PurchaseOrder>().Include(o => o.Items).SingleOrDefaultAsync(o => o.Id == request.Id, cancellationToken);
        if (order is null)
        {
            return Error.NotFound("PUR-1", "Errors.PurchaseOrders.NotFound");
        }

        var invalid = await PurchasingSupport.CheckBranchAndWarehouseAsync(db, branches, order.BranchId, request.WarehouseId, cancellationToken);
        if (invalid is not null)
        {
            return invalid;
        }

        var lines = await PurchasingSupport.ToOrderLinesAsync(db, request.Lines, cancellationToken);
        if (lines.IsFailure)
        {
            return lines.Error;
        }

        var revised = order.Revise(request.WarehouseId, request.OrderDate, request.ExpectedDate, request.Notes, lines.Value);
        if (revised.IsFailure)
        {
            return revised;
        }

        audit.Record("PurchaseOrder.Revised", nameof(PurchaseOrder), order.Id.ToString(), newValues: new { Total = order.Subtotal.Amount });
        await db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}

[RequiresPermission(Permissions.PurchaseOrders.Approve)]
[RequiresModule(ModuleCodes.Purchases)]
public sealed class ApprovePurchaseOrderHandler(IAppDbContext db, ICurrentUser user, IClock clock, IBranchAccess branches, IAuditWriter audit)
    : IHandler<ApprovePurchaseOrderCommand, Result>
{
    public async Task<Result> HandleAsync(ApprovePurchaseOrderCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var order = await db.Set<PurchaseOrder>().Include(o => o.Items).SingleOrDefaultAsync(o => o.Id == request.Id, cancellationToken);
        if (order is null)
        {
            return Error.NotFound("PUR-1", "Errors.PurchaseOrders.NotFound");
        }

        if (!await branches.CanAccessAsync(order.BranchId, cancellationToken))
        {
            return Error.Forbidden("BRN-3", "Errors.Branches.NoAccess");
        }

        var approved = order.Approve(user.UserId, order.CreatedBy, await InventorySupport.AllowSelfApprovalAsync(db, cancellationToken), clock.UtcNow.UtcDateTime);
        if (approved.IsFailure)
        {
            return approved;
        }

        audit.Record("PurchaseOrder.Approved", nameof(PurchaseOrder), order.Id.ToString());
        await db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}

[RequiresPermission(Permissions.PurchaseOrders.Manage)]
[RequiresModule(ModuleCodes.Purchases)]
public sealed class CancelPurchaseOrderHandler(IAppDbContext db, IAuditWriter audit) : IHandler<CancelPurchaseOrderCommand, Result>
{
    public async Task<Result> HandleAsync(CancelPurchaseOrderCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var order = await db.Set<PurchaseOrder>().Include(o => o.Items).SingleOrDefaultAsync(o => o.Id == request.Id, cancellationToken);
        if (order is null)
        {
            return Error.NotFound("PUR-1", "Errors.PurchaseOrders.NotFound");
        }

        var cancelled = order.Cancel();
        if (cancelled.IsFailure)
        {
            return cancelled;
        }

        audit.Record("PurchaseOrder.Cancelled", nameof(PurchaseOrder), order.Id.ToString());
        await db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}

[RequiresPermission(Permissions.PurchaseOrders.Manage)]
[RequiresModule(ModuleCodes.Purchases)]
public sealed class ClosePurchaseOrderHandler(IAppDbContext db, IAuditWriter audit) : IHandler<ClosePurchaseOrderCommand, Result>
{
    public async Task<Result> HandleAsync(ClosePurchaseOrderCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var order = await db.Set<PurchaseOrder>().SingleOrDefaultAsync(o => o.Id == request.Id, cancellationToken);
        if (order is null)
        {
            return Error.NotFound("PUR-1", "Errors.PurchaseOrders.NotFound");
        }

        var closed = order.Close();
        if (closed.IsFailure)
        {
            return closed;
        }

        audit.Record("PurchaseOrder.Closed", nameof(PurchaseOrder), order.Id.ToString());
        await db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}
