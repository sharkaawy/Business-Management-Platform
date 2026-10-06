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

    /// <summary>
    /// CNT-2 / CNT-3: brings each balance to the counted quantity. The live balance is read under the same row lock that
    /// the correcting <c>StockCount</c> movement is posted under, so a sale that lands between reading and posting cannot
    /// make the result wrong. An increase is valued at the warehouse's average cost (the last receipt's cost if there is no
    /// average yet). Posts into a frozen warehouse, as that is what a count is for.
    /// </summary>
    Task<Result<IReadOnlyList<CountOutcome>>> PostCountAsync(IReadOnlyList<StockCountTarget> targets, CancellationToken cancellationToken = default);

    /// <summary>
    /// RSV-1: holds stock for an order line. A hold cannot exceed what is on hand unless negative stock is allowed (and the
    /// caller may use it). All holds are made or none. Returns the reservation ids in request order.
    /// </summary>
    Task<Result<IReadOnlyList<Guid>>> ReserveAsync(IReadOnlyList<ReservationRequest> requests, CancellationToken cancellationToken = default);

    /// <summary>RSV-1: gives holds up on fulfilment (<see cref="ReservationStatus.Fulfilled"/>) or cancellation (<see cref="ReservationStatus.Released"/>). Already closed holds are skipped.</summary>
    Task<Result> CloseReservationsAsync(IReadOnlyList<Guid> reservationIds, ReservationStatus outcome, CancellationToken cancellationToken = default);
}

/// <summary>What a count found for one product, location and warehouse (CNT-2): the quantity on the shelf.</summary>
public sealed record StockCountTarget(
    Guid WarehouseId, Guid ProductId, Guid? LocationId, Quantity Counted, StockReferenceType ReferenceType, Guid ReferenceId, DateOnly DocumentDate);

/// <summary>
/// The result for one target. <see cref="SystemQuantity"/> is the live balance read under the row lock at the moment of
/// posting, so <see cref="Difference"/> (counted − system) is exact even while the warehouse keeps trading (CNT-2).
/// <see cref="Movement"/> is null when nothing differed.
/// </summary>
public sealed record CountOutcome(StockCountTarget Target, Quantity SystemQuantity, Quantity Difference, PostedMovement? Movement);

/// <summary>A hold on stock for one order line (RSV-1). The quantity is in the base unit.</summary>
public sealed record ReservationRequest(Guid SalesOrderItemId, Guid WarehouseId, Guid? LocationId, Guid ProductId, Quantity Quantity);
