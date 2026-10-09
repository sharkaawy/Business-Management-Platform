using Bmp.Domain.Common;
using Bmp.Domain.Core;

namespace Bmp.Domain.Inventory;

public enum StockCountStatus
{
    Draft,
    InProgress,
    Submitted,
    Approved,
    Cancelled,
}

/// <summary>What the snapshot saw for one product at one location (CNT-1).</summary>
public sealed record CountSnapshotLine(Guid ProductId, Guid? LocationId, Quantity SystemQuantity);

/// <summary>What the posting service found under the row lock at approval (CNT-2).</summary>
public sealed record CountApprovalLine(Guid ProductId, Guid? LocationId, Quantity SystemQuantityAtApproval, Quantity FinalDifference);

/// <summary>
/// ERD §5.3 (inventory.StockCount), CNT-1..4. Draft → InProgress (the snapshot is taken) → Submitted → Approved, or Cancelled
/// from any open state. The difference is recomputed against the live balance when approved (CNT-2), because the warehouse
/// may have kept trading since the snapshot.
/// </summary>
public sealed class StockCount : TenantEntity, IHasRowVersion, IAudited, IBranchScoped
{
    private readonly List<StockCountItem> _items = [];

    private StockCount()
    {
        Number = string.Empty;
    }

    public string Number { get; private set; }

    public Guid BranchId { get; private set; }

    public Guid WarehouseId { get; private set; }

    /// <summary>The Activity setting when the count was created (CNT-2). Freeze blocks movements while counting.</summary>
    public StockCountMode Mode { get; private set; }

    public StockCountStatus Status { get; private set; }

    public DateTime? StartedAtUtc { get; private set; }

    public DateTime? SubmittedAtUtc { get; private set; }

    public DateTime? ApprovedAtUtc { get; private set; }

    public Guid? ApprovedBy { get; private set; }

    /// <summary>The adjustment that records the result (CNT-3); null when nothing differed.</summary>
    public Guid? AdjustmentId { get; private set; }

    public IReadOnlyCollection<StockCountItem> Items => _items;

    public byte[] RowVersion { get; private set; } = [];

    /// <summary>CNT-4 holds while a count is in one of these states: a warehouse has at most one.</summary>
    public bool IsOpen => Status is StockCountStatus.Draft or StockCountStatus.InProgress or StockCountStatus.Submitted;

    public static StockCount Create(string number, Guid branchId, Guid warehouseId, StockCountMode mode)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(number);
        return new StockCount { Number = number, BranchId = branchId, WarehouseId = warehouseId, Mode = mode, Status = StockCountStatus.Draft };
    }

    /// <summary>CNT-1: records what the system holds now for every line, then opens the count.</summary>
    public Result Start(IReadOnlyList<CountSnapshotLine> snapshot, DateTime utcNow)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (Status != StockCountStatus.Draft)
        {
            return Error.BusinessRule("CNT-1", "Errors.Counts.NotDraft");
        }

        _items.AddRange(snapshot.Select(s => new StockCountItem(Id, s.ProductId, s.LocationId, s.SystemQuantity)));
        Status = StockCountStatus.InProgress;
        StartedAtUtc = utcNow;
        return Result.Success();
    }

    /// <summary>Records a counted quantity (base unit, zero or more). A product the snapshot did not list is added with a system quantity of 0.</summary>
    public Result Record(Guid productId, Guid? locationId, decimal counted)
    {
        if (Status != StockCountStatus.InProgress)
        {
            return Error.BusinessRule("CNT-1", "Errors.Counts.NotInProgress");
        }

        if (counted < 0 || !Quantity.HasValidScale(counted))
        {
            return Error.Validation("CNT-1", "Errors.Validation", new Dictionary<string, string[]> { ["Counted"] = ["Errors.Counts.CountedInvalid"] });
        }

        var item = _items.SingleOrDefault(i => i.ProductId == productId && i.LocationId == locationId);
        if (item is null)
        {
            item = new StockCountItem(Id, productId, locationId, Quantity.Zero);
            _items.Add(item);
        }

        item.SetCounted(Quantity.Of(counted));
        return Result.Success();
    }

    public Result Submit(DateTime utcNow)
    {
        if (Status != StockCountStatus.InProgress)
        {
            return Error.BusinessRule("CNT-1", "Errors.Counts.NotInProgress");
        }

        if (_items.All(i => i.CountedQuantity is null))
        {
            return Error.BusinessRule("CNT-1", "Errors.Counts.NothingCounted");
        }

        Status = StockCountStatus.Submitted;
        SubmittedAtUtc = utcNow;
        return Result.Success();
    }

    /// <summary>Checks the approval rules; the handler then posts the corrections and calls <see cref="Complete"/> with what it found.</summary>
    public Result CanApprove(Guid approverId, Guid creatorId, bool allowSelfApproval)
    {
        if (Status != StockCountStatus.Submitted)
        {
            return Error.BusinessRule("CNT-1", "Errors.Counts.NotSubmitted");
        }

        return approverId == creatorId && !allowSelfApproval ? Error.BusinessRule("ROL-5", "Errors.Counts.SelfApproval") : Result.Success();
    }

    public void Complete(Guid approverId, DateTime utcNow, IReadOnlyList<CountApprovalLine> lines, Guid? adjustmentId)
    {
        ArgumentNullException.ThrowIfNull(lines);
        foreach (var line in lines)
        {
            _items.Single(i => i.ProductId == line.ProductId && i.LocationId == line.LocationId).Settle(line.SystemQuantityAtApproval, line.FinalDifference);
        }

        Status = StockCountStatus.Approved;
        ApprovedAtUtc = utcNow;
        ApprovedBy = approverId;
        AdjustmentId = adjustmentId;
    }

    public Result Cancel()
    {
        if (!IsOpen)
        {
            return Error.BusinessRule("CNT-1", "Errors.Counts.CannotCancel");
        }

        Status = StockCountStatus.Cancelled;
        return Result.Success();
    }
}

/// <summary>ERD §5.3 (inventory.StockCountItem).</summary>
public sealed class StockCountItem : TenantEntity, IAudited
{
    private StockCountItem()
    {
    }

    internal StockCountItem(Guid countId, Guid productId, Guid? locationId, Quantity systemQuantityAtStart)
    {
        CountId = countId;
        ProductId = productId;
        LocationId = locationId;
        SystemQuantityAtStart = systemQuantityAtStart;
    }

    public Guid CountId { get; private set; }

    public Guid ProductId { get; private set; }

    public Guid? LocationId { get; private set; }

    /// <summary>CNT-1: the balance when the count started.</summary>
    public Quantity SystemQuantityAtStart { get; private set; }

    /// <summary>Null = not counted: it is left out of the result.</summary>
    public Quantity? CountedQuantity { get; private set; }

    public Quantity? SystemQuantityAtApproval { get; private set; }

    /// <summary>CNT-2: counted − the live balance at approval.</summary>
    public Quantity? FinalDifference { get; private set; }

    internal void SetCounted(Quantity counted) => CountedQuantity = counted;

    internal void Settle(Quantity systemAtApproval, Quantity difference)
    {
        SystemQuantityAtApproval = systemAtApproval;
        FinalDifference = difference;
    }
}
