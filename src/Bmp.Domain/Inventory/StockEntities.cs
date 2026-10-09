using Bmp.Domain.Common;

namespace Bmp.Domain.Inventory;

/// <summary>ERD §5.2. The sign of a movement comes from its type; the stored quantity is always positive (STK-4).</summary>
public enum StockMovementType
{
    PurchaseReceipt,
    SalesReturn,
    TransferIn,
    AdjustmentIn,
    OpeningBalance,
    StockCountIn,
    Sale,
    PurchaseReturn,
    TransferOut,
    AdjustmentOut,
    StockCountOut,
}

/// <summary>The document that produced a movement (STK-6). There is no manual "edit stock" path.</summary>
public enum StockReferenceType
{
    Invoice,
    SalesReturn,
    PurchaseInvoice,
    PurchaseReturn,
    StockTransfer,
    StockAdjustment,
    StockCount,
    OpeningBalance,
}

public static class StockMovementTypes
{
    public static bool IsIn(this StockMovementType type) => type is
        StockMovementType.PurchaseReceipt or StockMovementType.SalesReturn or StockMovementType.TransferIn
        or StockMovementType.AdjustmentIn or StockMovementType.OpeningBalance or StockMovementType.StockCountIn;

    /// <summary>+1 for Stock In (STK-7), −1 for Stock Out (STK-8).</summary>
    public static short Direction(this StockMovementType type) => type.IsIn() ? (short)1 : (short)-1;

    /// <summary>The type that undoes <paramref name="type"/> (STK-3).</summary>
    public static StockMovementType Opposite(this StockMovementType type) => type switch
    {
        StockMovementType.PurchaseReceipt => StockMovementType.PurchaseReturn,
        StockMovementType.PurchaseReturn => StockMovementType.PurchaseReceipt,
        StockMovementType.SalesReturn => StockMovementType.Sale,
        StockMovementType.Sale => StockMovementType.SalesReturn,
        StockMovementType.TransferIn => StockMovementType.TransferOut,
        StockMovementType.TransferOut => StockMovementType.TransferIn,
        StockMovementType.AdjustmentIn or StockMovementType.OpeningBalance or StockMovementType.StockCountIn => StockMovementType.AdjustmentOut,
        StockMovementType.AdjustmentOut or StockMovementType.StockCountOut => StockMovementType.AdjustmentIn,
        _ => throw new ArgumentOutOfRangeException(nameof(type)),
    };
}

/// <summary>
/// ERD §5.1 (inventory.StockBalance): quantity per warehouse, product and optional location. Read-only here: only
/// <c>StockPostingService</c> changes it, with one guarded UPDATE (STK-1, STK-10, D3, R6).
/// </summary>
public sealed class StockBalance : TenantEntity, IHasRowVersion, IWarehouseScoped
{
    private StockBalance()
    {
    }

    public Guid WarehouseId { get; private set; }

    public Guid ProductId { get; private set; }

    public Guid? LocationId { get; private set; }

    /// <summary>Base unit (STK-4). May be negative only where the policy allows it (STK-11).</summary>
    public Quantity Quantity { get; private set; }

    public Quantity ReservedQuantity { get; private set; }

    public DateTime LastMovementAtUtc { get; private set; }

    public byte[] RowVersion { get; private set; } = [];

    /// <summary>STK-5.</summary>
    public Quantity AvailableQuantity => Quantity - ReservedQuantity;
}

/// <summary>
/// ERD §5.1 (inventory.StockValuation, E-10): cost per warehouse and product. <see cref="TotalValue"/> is the source of
/// truth for stock value and equals Σ movement costs exactly.
/// </summary>
public sealed class StockValuation : TenantEntity, IHasRowVersion, IWarehouseScoped
{
    private StockValuation()
    {
    }

    public Guid WarehouseId { get; private set; }

    public Guid ProductId { get; private set; }

    /// <summary>Σ of the location balances (reconciled, R7).</summary>
    public Quantity Quantity { get; private set; }

    public Money TotalValue { get; private set; }

    public Cost AverageCost { get; private set; }

    public Cost? LastInCost { get; private set; }

    public byte[] RowVersion { get; private set; } = [];
}

/// <summary>
/// ERD §5.2 (inventory.StockMovement): the append-only ledger (STK-1..4). A database trigger rejects UPDATE and DELETE;
/// a correction is a reversal movement that points at the original.
/// </summary>
public sealed class StockMovement : TenantEntity, IBranchScoped
{
    private StockMovement()
    {
    }

    internal StockMovement(
        Guid branchId, Guid warehouseId, Guid? locationId, Guid productId, StockMovementType movementType, Quantity quantity,
        Cost unitCost, Money totalCost, Quantity balanceBefore, Quantity balanceAfter, Cost averageCostBefore, Cost averageCostAfter,
        StockReferenceType referenceType, Guid referenceId, Guid? referenceLineId, Guid? reversalOfMovementId, DateOnly documentDate,
        DateTime occurredAtUtc)
    {
        if (!quantity.IsPositive)
        {
            throw new DomainException("A stock movement quantity is always positive (STK-4).");
        }

        BranchId = branchId;
        WarehouseId = warehouseId;
        LocationId = locationId;
        ProductId = productId;
        MovementType = movementType;
        Direction = movementType.Direction();
        Quantity = quantity;
        UnitCost = unitCost;
        TotalCost = totalCost;
        BalanceBefore = balanceBefore;
        BalanceAfter = balanceAfter;
        AverageCostBefore = averageCostBefore;
        AverageCostAfter = averageCostAfter;
        ReferenceType = referenceType;
        ReferenceId = referenceId;
        ReferenceLineId = referenceLineId;
        ReversalOfMovementId = reversalOfMovementId;
        DocumentDate = documentDate;
        OccurredAtUtc = occurredAtUtc;
    }

    public Guid BranchId { get; private set; }

    public Guid WarehouseId { get; private set; }

    public Guid? LocationId { get; private set; }

    public Guid ProductId { get; private set; }

    public StockMovementType MovementType { get; private set; }

    public short Direction { get; private set; }

    public Quantity Quantity { get; private set; }

    public Cost UnitCost { get; private set; }

    public Money TotalCost { get; private set; }

    /// <summary>The location balance around this movement (STK-2).</summary>
    public Quantity BalanceBefore { get; private set; }

    public Quantity BalanceAfter { get; private set; }

    public Cost AverageCostBefore { get; private set; }

    public Cost AverageCostAfter { get; private set; }

    public StockReferenceType ReferenceType { get; private set; }

    public Guid ReferenceId { get; private set; }

    public Guid? ReferenceLineId { get; private set; }

    /// <summary>Set on a reversal; a movement is reversed at most once (STK-3).</summary>
    public Guid? ReversalOfMovementId { get; private set; }

    public DateOnly DocumentDate { get; private set; }

    public DateTime OccurredAtUtc { get; private set; }
}

public enum ReservationStatus
{
    Active,
    Fulfilled,
    Released,
}

/// <summary>
/// ERD §5.3 (inventory.StockReservation), RSV-1. A confirmed sales order holds stock back from other sales; fulfilment or
/// cancellation gives the hold up. <see cref="StockBalance.ReservedQuantity"/> is the sum of the active reservations
/// (reconciled, R7). Created and closed only by the stock posting service, which keeps the two in step.
/// </summary>
public sealed class StockReservation : TenantEntity
{
    private StockReservation()
    {
    }

    internal StockReservation(Guid salesOrderItemId, Guid warehouseId, Guid? locationId, Guid productId, Quantity quantity)
    {
        if (!quantity.IsPositive)
        {
            throw new DomainException("A reservation quantity is positive.");
        }

        SalesOrderItemId = salesOrderItemId;
        WarehouseId = warehouseId;
        LocationId = locationId;
        ProductId = productId;
        Quantity = quantity;
        Status = ReservationStatus.Active;
    }

    /// <summary>The order line holding the stock. Sales orders arrive in Phase 7, so this has no foreign key yet.</summary>
    public Guid SalesOrderItemId { get; private set; }

    public Guid WarehouseId { get; private set; }

    public Guid? LocationId { get; private set; }

    public Guid ProductId { get; private set; }

    /// <summary>Base unit.</summary>
    public Quantity Quantity { get; private set; }

    public ReservationStatus Status { get; private set; }

    public DateTime? ReleasedAtUtc { get; private set; }

    internal void Close(ReservationStatus status, DateTime utcNow)
    {
        Status = status;
        ReleasedAtUtc = utcNow;
    }
}
