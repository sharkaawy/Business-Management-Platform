using Bmp.Domain.Common;

namespace Bmp.Domain.Inventory;

/// <summary>TRF-3: no in-transit state in v1; stock moves when the transfer is posted.</summary>
public enum TransferStatus
{
    Draft,
    Approved,
    Posted,
    Cancelled,
}

public sealed record TransferLineInput(
    Guid ProductId, Guid UnitId, decimal ConversionFactor, decimal Quantity, Guid? SourceLocationId, Guid? DestinationLocationId);

/// <summary>
/// ERD §5.3 (inventory.StockTransfer), TRF-1..4, ROL-5. The movements are posted by the handler through the stock posting
/// service, which values the stock leaving at the source's average cost and carries that cost to the receiving warehouse
/// (STK-15); the aggregate records the outcome.
/// </summary>
public sealed class StockTransfer : TenantEntity, IHasRowVersion, IAudited, IBranchScoped
{
    private readonly List<StockTransferItem> _items = [];

    private StockTransfer()
    {
        Number = string.Empty;
    }

    public string Number { get; private set; }

    /// <summary>The source warehouse's branch (TRF-1).</summary>
    public Guid BranchId { get; private set; }

    public Guid SourceWarehouseId { get; private set; }

    public Guid DestinationWarehouseId { get; private set; }

    public TransferStatus Status { get; private set; }

    public DateOnly TransferDate { get; private set; }

    public DateTime? ApprovedAtUtc { get; private set; }

    public Guid? ApprovedBy { get; private set; }

    public DateTime? PostedAtUtc { get; private set; }

    public Guid? PostedBy { get; private set; }

    /// <summary>TRF-4: set on the transfer that undoes another.</summary>
    public Guid? ReversalOfTransferId { get; private set; }

    public string? Notes { get; private set; }

    public IReadOnlyCollection<StockTransferItem> Items => _items;

    public byte[] RowVersion { get; private set; } = [];

    public static Result<StockTransfer> Create(
        string number, Guid branchId, Guid sourceWarehouseId, Guid destinationWarehouseId, DateOnly date, string? notes,
        IReadOnlyList<TransferLineInput> lines, Guid? reversalOfTransferId = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(number);
        if (sourceWarehouseId == destinationWarehouseId)
        {
            return Error.BusinessRule("TRF-1", "Errors.Transfers.SameWarehouse");
        }

        var transfer = new StockTransfer
        {
            Number = number,
            BranchId = branchId,
            SourceWarehouseId = sourceWarehouseId,
            DestinationWarehouseId = destinationWarehouseId,
            Status = TransferStatus.Draft,
            ReversalOfTransferId = reversalOfTransferId,
        };

        var set = transfer.SetContent(date, notes, lines);
        return set.IsFailure ? set.Error : transfer;
    }

    public Result Revise(DateOnly date, string? notes, IReadOnlyList<TransferLineInput> lines) =>
        Status != TransferStatus.Draft ? Error.BusinessRule("TRF-4", "Errors.Transfers.NotDraft") : SetContent(date, notes, lines);

    /// <summary>ROL-5: a different user from the creator, unless the Activity allows self-approval.</summary>
    public Result Approve(Guid approverId, Guid creatorId, bool allowSelfApproval, DateTime utcNow)
    {
        if (Status != TransferStatus.Draft)
        {
            return Error.BusinessRule("TRF-4", "Errors.Transfers.NotDraft");
        }

        if (_items.Count == 0)
        {
            return Error.BusinessRule("TRF-1", "Errors.Transfers.NoLines");
        }

        if (approverId == creatorId && !allowSelfApproval)
        {
            return Error.BusinessRule("ROL-5", "Errors.Transfers.SelfApproval");
        }

        Status = TransferStatus.Approved;
        ApprovedAtUtc = utcNow;
        ApprovedBy = approverId;
        return Result.Success();
    }

    /// <summary>TRF-2: the movements are in the ledger. <paramref name="unitCosts"/> maps each item to the cost it left the source with.</summary>
    public Result MarkPosted(Guid userId, DateTime utcNow, IReadOnlyDictionary<Guid, Cost> unitCosts)
    {
        if (Status != TransferStatus.Approved)
        {
            return Error.BusinessRule("TRF-4", "Errors.Transfers.NotApproved");
        }

        foreach (var item in _items)
        {
            item.SetCost(unitCosts[item.Id]);
        }

        Status = TransferStatus.Posted;
        PostedAtUtc = utcNow;
        PostedBy = userId;
        return Result.Success();
    }

    /// <summary>A Posted transfer is final (TRF-4); a mistaken one is fixed with a reverse transfer.</summary>
    public Result Cancel()
    {
        if (Status is not (TransferStatus.Draft or TransferStatus.Approved))
        {
            return Error.BusinessRule("TRF-4", "Errors.Transfers.CannotCancel");
        }

        Status = TransferStatus.Cancelled;
        return Result.Success();
    }

    private Result SetContent(DateOnly date, string? notes, IReadOnlyList<TransferLineInput> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        if (lines.Count == 0)
        {
            return Error.Validation("TRF-1", "Errors.Validation", new Dictionary<string, string[]> { ["Lines"] = ["Errors.Transfers.NoLines"] });
        }

        var items = new List<StockTransferItem>();
        var lineNo = 1;
        foreach (var line in lines)
        {
            var item = StockTransferItem.Create(lineNo++, line);
            if (item.IsFailure)
            {
                return item.Error;
            }

            items.Add(item.Value);
        }

        TransferDate = date;
        Notes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim();
        _items.Clear();
        _items.AddRange(items);
        return Result.Success();
    }
}

/// <summary>ERD §5.3 (inventory.StockTransferItem).</summary>
public sealed class StockTransferItem : TenantEntity, IAudited
{
    private StockTransferItem()
    {
    }

    public Guid TransferId { get; private set; }

    public int LineNo { get; private set; }

    public Guid ProductId { get; private set; }

    public Guid UnitId { get; private set; }

    public decimal ConversionFactor { get; private set; }

    /// <summary>In the document unit; always positive.</summary>
    public Quantity Quantity { get; private set; }

    /// <summary>What moves (STK-4).</summary>
    public Quantity BaseQuantity { get; private set; }

    public Guid? SourceLocationId { get; private set; }

    public Guid? DestinationLocationId { get; private set; }

    /// <summary>Set at Post from the source's average cost (STK-15).</summary>
    public Cost? UnitCost { get; private set; }

    internal static Result<StockTransferItem> Create(int lineNo, TransferLineInput line)
    {
        ArgumentNullException.ThrowIfNull(line);
        var errors = new Dictionary<string, string[]>();

        if (line.Quantity <= 0 || !Quantity.HasValidScale(line.Quantity))
        {
            errors[$"Lines[{lineNo}].Quantity"] = ["Errors.Transfers.QuantityInvalid"];
        }

        if (line.ConversionFactor <= 0)
        {
            errors[$"Lines[{lineNo}].ConversionFactor"] = ["Errors.Products.FactorInvalid"];
        }

        if (errors.Count > 0)
        {
            return Error.Validation("TRF-1", "Errors.Validation", errors);
        }

        var quantity = Quantity.Of(line.Quantity);
        return new StockTransferItem
        {
            LineNo = lineNo,
            ProductId = line.ProductId,
            UnitId = line.UnitId,
            ConversionFactor = line.ConversionFactor,
            Quantity = quantity,
            BaseQuantity = quantity.ToBase(line.ConversionFactor),
            SourceLocationId = line.SourceLocationId,
            DestinationLocationId = line.DestinationLocationId,
        };
    }

    internal void SetCost(Cost cost) => UnitCost = cost;
}
