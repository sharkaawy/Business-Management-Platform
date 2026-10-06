using Bmp.Application.Abstractions;
using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Authorization;
using Bmp.Domain.Common;
using Bmp.Domain.Core;
using Bmp.Domain.Inventory;
using Microsoft.EntityFrameworkCore;

namespace Bmp.Application.Inventory;

/// <summary>
/// Stock on hand per warehouse and product, summed over locations. Costs and values are omitted without
/// <c>Inventory.ViewValuation</c> (P-4). A negative balance is flagged (STK-13).
/// </summary>
public sealed record StockOnHandQuery(
    Guid? WarehouseId = null, Guid? ProductId = null, Guid? CategoryId = null, string? Search = null, bool OnlyNegative = false, bool OnlyBelowReorder = false)
    : IQuery<Result<IReadOnlyList<StockOnHandRow>>>;

public sealed record StockOnHandRow(
    Guid WarehouseId, string WarehouseName, Guid ProductId, string ProductName, string? Sku, decimal Quantity, decimal Reserved, decimal Available,
    decimal? ReorderLevel, bool IsNegative, bool IsBelowReorder, decimal? AverageCost, decimal? Value);

/// <summary>The ledger of one product in one warehouse, oldest first, with the balance after each movement.</summary>
public sealed record StockLedgerQuery(Guid WarehouseId, Guid ProductId, DateOnly? From = null, DateOnly? To = null, int Skip = 0, int Take = 100)
    : IQuery<Result<StockLedgerPage>>;

public sealed record StockLedgerPage(IReadOnlyList<StockLedgerRow> Rows, int Total);

/// <summary><c>Quantity</c> is signed (in is positive). Costs are null without <c>Inventory.ViewValuation</c>.</summary>
public sealed record StockLedgerRow(
    Guid Id, DateOnly DocumentDate, DateTime OccurredAtUtc, StockMovementType Type, StockReferenceType ReferenceType, Guid ReferenceId, Guid? LocationId,
    decimal Quantity, decimal BalanceBefore, decimal BalanceAfter, decimal? UnitCost, decimal? TotalCost, bool IsReversal);

/// <summary>What the stock is worth now, per product and in total. Needs <c>Inventory.ViewValuation</c>.</summary>
public sealed record StockValuationQuery(Guid? WarehouseId = null) : IQuery<Result<StockValuationReport>>;

public sealed record StockValuationReport(IReadOnlyList<StockValuationRow> Rows, decimal TotalValue);

public sealed record StockValuationRow(Guid WarehouseId, string WarehouseName, Guid ProductId, string ProductName, decimal Quantity, decimal AverageCost, decimal Value);

[RequiresPermission(Permissions.Inventory.View)]
[RequiresModule(ModuleCodes.Inventory)]
public sealed class StockOnHandHandler(IAppDbContext db, IPermissionService permissions) : IHandler<StockOnHandQuery, Result<IReadOnlyList<StockOnHandRow>>>
{
    public async Task<Result<IReadOnlyList<StockOnHandRow>>> HandleAsync(StockOnHandQuery request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var warehouse = request.WarehouseId;
        var product = request.ProductId;
        var balances = await db.Set<StockBalance>().AsNoTracking()
            .Where(b => (warehouse == null || b.WarehouseId == warehouse) && (product == null || b.ProductId == product))
            .ToListAsync(cancellationToken);

        var term = string.IsNullOrWhiteSpace(request.Search) ? null : request.Search.Trim();
        var category = request.CategoryId;
        var productIds = balances.Select(b => b.ProductId).Distinct().ToList();
        var products = await db.Set<Product>().AsNoTracking()
            .Where(p => productIds.Contains(p.Id) && (category == null || p.CategoryId == category)
                && (term == null || p.Name.Contains(term) || (p.Sku != null && p.Sku.Contains(term))))
            .ToDictionaryAsync(p => p.Id, cancellationToken);
        var warehouses = await db.Set<Warehouse>().AsNoTracking().ToDictionaryAsync(w => w.Id, w => w.Name, cancellationToken);
        var valuations = (await db.Set<StockValuation>().AsNoTracking().ToListAsync(cancellationToken)).ToDictionary(v => (v.WarehouseId, v.ProductId));
        var seeCost = await InventorySupport.CanSeeCostAsync(permissions, cancellationToken);

        var rows = balances
            .Where(b => products.ContainsKey(b.ProductId))
            .GroupBy(b => (b.WarehouseId, b.ProductId))
            .Select(g =>
            {
                var p = products[g.Key.ProductId];
                var quantity = g.Sum(b => b.Quantity.Value);
                var reserved = g.Sum(b => b.ReservedQuantity.Value);
                var below = p.ReorderLevel is { } level && quantity <= level.Value;
                valuations.TryGetValue(g.Key, out var valuation);
                return new StockOnHandRow(
                    g.Key.WarehouseId, warehouses.GetValueOrDefault(g.Key.WarehouseId, string.Empty), p.Id, p.Name, p.Sku, quantity, reserved, quantity - reserved,
                    p.ReorderLevel?.Value, quantity < 0, below, seeCost ? valuation?.AverageCost.Value : null, seeCost ? valuation?.TotalValue.Amount : null);
            })
            .Where(r => (!request.OnlyNegative || r.IsNegative) && (!request.OnlyBelowReorder || r.IsBelowReorder))
            .OrderBy(r => r.ProductName).ThenBy(r => r.WarehouseName)
            .ToList();
        return Result.Success<IReadOnlyList<StockOnHandRow>>(rows);
    }
}

[RequiresPermission(Permissions.Inventory.View)]
[RequiresModule(ModuleCodes.Inventory)]
public sealed class StockLedgerHandler(IAppDbContext db, IPermissionService permissions) : IHandler<StockLedgerQuery, Result<StockLedgerPage>>
{
    public async Task<Result<StockLedgerPage>> HandleAsync(StockLedgerQuery request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var warehouse = request.WarehouseId;
        var product = request.ProductId;
        var from = request.From;
        var to = request.To;
        var query = db.Set<StockMovement>().AsNoTracking()
            .Where(m => m.WarehouseId == warehouse && m.ProductId == product && (from == null || m.DocumentDate >= from) && (to == null || m.DocumentDate <= to));

        var total = await query.CountAsync(cancellationToken);
        var page = await query.OrderBy(m => m.OccurredAtUtc).ThenBy(m => m.Id)
            .Skip(Math.Max(0, request.Skip)).Take(Math.Clamp(request.Take, 1, 200))
            .ToListAsync(cancellationToken);
        var seeCost = await InventorySupport.CanSeeCostAsync(permissions, cancellationToken);

        return new StockLedgerPage(
            [.. page.Select(m => new StockLedgerRow(
                m.Id, m.DocumentDate, m.OccurredAtUtc, m.MovementType, m.ReferenceType, m.ReferenceId, m.LocationId, m.Direction * m.Quantity.Value,
                m.BalanceBefore.Value, m.BalanceAfter.Value, seeCost ? m.UnitCost.Value : null, seeCost ? m.TotalCost.Amount : null, m.ReversalOfMovementId is not null))],
            total);
    }
}

[RequiresPermission(Permissions.Inventory.ViewValuation)]
[RequiresModule(ModuleCodes.Inventory)]
public sealed class StockValuationHandler(IAppDbContext db) : IHandler<StockValuationQuery, Result<StockValuationReport>>
{
    public async Task<Result<StockValuationReport>> HandleAsync(StockValuationQuery request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var warehouse = request.WarehouseId;
        var valuations = await db.Set<StockValuation>().AsNoTracking().Where(v => warehouse == null || v.WarehouseId == warehouse).ToListAsync(cancellationToken);
        var warehouses = await db.Set<Warehouse>().AsNoTracking().ToDictionaryAsync(w => w.Id, w => w.Name, cancellationToken);
        var productIds = valuations.Select(v => v.ProductId).Distinct().ToList();
        var products = await db.Set<Product>().AsNoTracking().Where(p => productIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.Name, cancellationToken);

        var rows = valuations
            .Select(v => new StockValuationRow(
                v.WarehouseId, warehouses.GetValueOrDefault(v.WarehouseId, string.Empty), v.ProductId, products.GetValueOrDefault(v.ProductId, string.Empty),
                v.Quantity.Value, v.AverageCost.Value, v.TotalValue.Amount))
            .OrderBy(r => r.WarehouseName).ThenBy(r => r.ProductName)
            .ToList();
        return new StockValuationReport(rows, Money.Sum(valuations.Select(v => v.TotalValue)).Amount);
    }
}
