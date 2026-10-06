using Bmp.Domain.Common;
using Bmp.Domain.Inventory;

namespace Bmp.Application.Abstractions;

/// <summary>
/// One stock change. <see cref="Quantity"/> is positive and in the product's base unit; the direction comes from
/// <see cref="Type"/> (STK-4).
/// </summary>
/// <param name="UnitCost">Required for Stock In (STK-7). For Stock Out it is normally omitted (the current average is used,
/// STK-8) and given only to carry an exact original cost: transfers (STK-15) and reversals (STK-3).</param>
/// <param name="IgnoreFreeze">Only a stock count posts into a warehouse frozen for counting (CNT-2).</param>
public sealed record StockPostingLine(
    Guid WarehouseId,
    Guid ProductId,
    Guid? LocationId,
    StockMovementType Type,
    Quantity Quantity,
    Cost? UnitCost,
    StockReferenceType ReferenceType,
    Guid ReferenceId,
    Guid? ReferenceLineId,
    DateOnly DocumentDate,
    bool IgnoreFreeze = false);

public sealed record PostedMovement(
    Guid MovementId,
    Guid WarehouseId,
    Guid ProductId,
    StockMovementType Type,
    Quantity Quantity,
    Cost UnitCost,
    Money TotalCost,
    Quantity BalanceBefore,
    Quantity BalanceAfter);

/// <summary>
/// The only writer of stock (D3, STK-1). Each call posts the movements, updates the balances and the valuation, and
/// saves, all inside the caller's open transaction (STK-2); it throws when none is open. Balances are touched in a
/// fixed order (warehouse, product, location) so two documents cannot deadlock each other (Architecture §7).
/// </summary>
public interface IStockPostingService
{
    /// <summary>
    /// Posts all lines or none: the first failure is returned and the caller's transaction must roll back
    /// (<c>commitWhen</c> on a failed <c>Result</c> does that).
    /// </summary>
    Task<Result<IReadOnlyList<PostedMovement>>> PostAsync(IReadOnlyList<StockPostingLine> lines, CancellationToken cancellationToken = default);

    /// <summary>
    /// STK-3: undoes a movement with an opposite one that carries the original cost exactly and points back at it.
    /// A movement can be reversed once.
    /// </summary>
    Task<Result<PostedMovement>> ReverseAsync(
        Guid movementId, StockReferenceType referenceType, Guid referenceId, DateOnly documentDate, CancellationToken cancellationToken = default);
}
