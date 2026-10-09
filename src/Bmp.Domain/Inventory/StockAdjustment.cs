using Bmp.Domain.Common;

namespace Bmp.Domain.Inventory;

public enum AdjustmentKind
{
    Adjustment,
    OpeningBalance,
    Count,
}

/// <summary>ADJ-1.</summary>
public enum AdjustmentReason
{
    Damage,
    Loss,
    Expiry,
    Found,
    Correction,
    Other,
    Opening,
    Count,
}

/// <summary>ADJ-1: Draft → Submitted → Approved → Posted, or Rejected. Approval posts at once (ADJ-3), so Posted follows it directly.</summary>
public enum AdjustmentStatus
{
    Draft,
    Submitted,
    Approved,
    Posted,
    Rejected,
}

/// <summary>One line as entered: the quantity is signed and in the document unit; the base quantity is derived from the factor.</summary>
public sealed record AdjustmentLineInput(
    Guid ProductId, Guid? LocationId, Guid UnitId, decimal ConversionFactor, decimal QuantityDifference, decimal? UnitCost, string? Notes);

/// <summary>
/// ERD §5.3 (inventory.StockAdjustment), ADJ-1..3, ROL-5. A rich aggregate: every state change is a method that returns
/// a <see cref="Result"/>. It records what was decided; the movements are posted by the handler through the stock
/// posting service in the same transaction.
/// </summary>
public sealed class StockAdjustment : TenantEntity, IHasRowVersion, IAudited, IBranchScoped
{
    private readonly List<StockAdjustmentItem> _items = [];

    private StockAdjustment()
    {
        Number = string.Empty;
    }

    public string Number { get; private set; }

    public Guid BranchId { get; private set; }

    public Guid WarehouseId { get; private set; }

    public AdjustmentKind Kind { get; private set; }

    public AdjustmentReason Reason { get; private set; }

    public string? ReasonNote { get; private set; }

    public AdjustmentStatus Status { get; private set; }

    public Guid? StockCountId { get; private set; }

    public DateTime? SubmittedAtUtc { get; private set; }

    public Guid? SubmittedBy { get; private set; }

    public DateTime? ApprovedAtUtc { get; private set; }

    public Guid? ApprovedBy { get; private set; }

    public string? RejectedReason { get; private set; }

    public DateTime? PostedAtUtc { get; private set; }

    public IReadOnlyCollection<StockAdjustmentItem> Items => _items;

    public byte[] RowVersion { get; private set; } = [];

    public static Result<StockAdjustment> Create(
        string number, Guid branchId, Guid warehouseId, AdjustmentKind kind, AdjustmentReason reason, string? reasonNote,
        IReadOnlyList<AdjustmentLineInput> lines, Guid? stockCountId = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(number);
        if (branchId == Guid.Empty || warehouseId == Guid.Empty)
        {
            throw new DomainException("An adjustment belongs to a warehouse and its branch.");
        }

        var adjustment = new StockAdjustment
        {
            Number = number,
            BranchId = branchId,
            WarehouseId = warehouseId,
            Kind = kind,
            Status = AdjustmentStatus.Draft,
            StockCountId = stockCountId,
        };

        var set = adjustment.SetContent(reason, reasonNote, lines);
        return set.IsFailure ? set.Error : adjustment;
    }

    /// <summary>Only a Draft can be edited.</summary>
    public Result Revise(AdjustmentReason reason, string? reasonNote, IReadOnlyList<AdjustmentLineInput> lines) =>
        Status != AdjustmentStatus.Draft ? Error.BusinessRule("ADJ-1", "Errors.Adjustments.NotDraft") : SetContent(reason, reasonNote, lines);

    public Result Submit(Guid userId, DateTime utcNow)
    {
        if (Status != AdjustmentStatus.Draft)
        {
            return Error.BusinessRule("ADJ-1", "Errors.Adjustments.NotDraft");
        }

        if (_items.Count == 0)
        {
            return Error.BusinessRule("ADJ-1", "Errors.Adjustments.NoLines");
        }

        Status = AdjustmentStatus.Submitted;
        SubmittedAtUtc = utcNow;
        SubmittedBy = userId;
        return Result.Success();
    }

    /// <summary>ADJ-2, ROL-5: a different user from the creator, unless the Activity allows self-approval.</summary>
    public Result Approve(Guid approverId, Guid creatorId, bool allowSelfApproval, DateTime utcNow)
    {
        if (Status != AdjustmentStatus.Submitted)
        {
            return Error.BusinessRule("ADJ-1", "Errors.Adjustments.NotSubmitted");
        }

        if (approverId == creatorId && !allowSelfApproval)
        {
            return Error.BusinessRule("ROL-5", "Errors.Adjustments.SelfApproval");
        }

        Status = AdjustmentStatus.Approved;
        ApprovedAtUtc = utcNow;
        ApprovedBy = approverId;
        return Result.Success();
    }

    /// <summary>The movements for an approved adjustment are in the ledger (ADJ-3).</summary>
    public Result MarkPosted(DateTime utcNow)
    {
        // An opening balance and a count result are posted straight from Draft: their authority is the permission or the count's approval.
        var postedDirectly = Status == AdjustmentStatus.Draft && Kind is AdjustmentKind.OpeningBalance or AdjustmentKind.Count;
        if (Status != AdjustmentStatus.Approved && !postedDirectly)
        {
            return Error.BusinessRule("ADJ-1", "Errors.Adjustments.NotApproved");
        }

        Status = AdjustmentStatus.Posted;
        PostedAtUtc = utcNow;
        return Result.Success();
    }

    public Result Reject(Guid userId, string? reason, DateTime utcNow)
    {
        if (Status != AdjustmentStatus.Submitted)
        {
            return Error.BusinessRule("ADJ-1", "Errors.Adjustments.NotSubmitted");
        }

        Status = AdjustmentStatus.Rejected;
        RejectedReason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
        ApprovedAtUtc = utcNow;
        ApprovedBy = userId;
        return Result.Success();
    }

    private Result SetContent(AdjustmentReason reason, string? reasonNote, IReadOnlyList<AdjustmentLineInput> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);

        var allowed = Kind switch
        {
            AdjustmentKind.OpeningBalance => reason == AdjustmentReason.Opening,
            AdjustmentKind.Count => reason == AdjustmentReason.Count,
            _ => reason is AdjustmentReason.Damage or AdjustmentReason.Loss or AdjustmentReason.Expiry or AdjustmentReason.Found
                or AdjustmentReason.Correction or AdjustmentReason.Other,
        };
        if (!allowed)
        {
            return Error.Validation("ADJ-1", "Errors.Validation", new Dictionary<string, string[]> { ["Reason"] = ["Errors.Adjustments.ReasonNotAllowed"] });
        }

        if (reason == AdjustmentReason.Other && string.IsNullOrWhiteSpace(reasonNote))
        {
            return Error.Validation("ADJ-1", "Errors.Validation", new Dictionary<string, string[]> { ["ReasonNote"] = ["Errors.Required"] });
        }

        var items = new List<StockAdjustmentItem>();
        var lineNo = 1;
        foreach (var line in lines)
        {
            var item = StockAdjustmentItem.Create(lineNo++, line, Kind);
            if (item.IsFailure)
            {
                return item.Error;
            }

            items.Add(item.Value);
        }

        Reason = reason;
        ReasonNote = string.IsNullOrWhiteSpace(reasonNote) ? null : reasonNote.Trim();
        _items.Clear();
        _items.AddRange(items);
        return Result.Success();
    }
}

/// <summary>ERD §5.3 (inventory.StockAdjustmentItem). <see cref="BaseQuantityDifference"/> is what moves stock (STK-4).</summary>
public sealed class StockAdjustmentItem : TenantEntity, IAudited
{
    private StockAdjustmentItem()
    {
    }

    public Guid AdjustmentId { get; private set; }

    public int LineNo { get; private set; }

    public Guid ProductId { get; private set; }

    public Guid? LocationId { get; private set; }

    public Guid UnitId { get; private set; }

    public decimal ConversionFactor { get; private set; }

    /// <summary>Signed, in the document unit; never zero.</summary>
    public Quantity QuantityDifference { get; private set; }

    /// <summary>Signed, in the base unit.</summary>
    public Quantity BaseQuantityDifference { get; private set; }

    /// <summary>Required for an increase (STK-7); an decrease is valued at the current average (STK-8).</summary>
    public Cost? UnitCost { get; private set; }

    public string? Notes { get; private set; }

    internal static Result<StockAdjustmentItem> Create(int lineNo, AdjustmentLineInput line, AdjustmentKind kind)
    {
        ArgumentNullException.ThrowIfNull(line);
        var errors = new Dictionary<string, string[]>();

        if (line.QuantityDifference == 0 || !Quantity.HasValidScale(line.QuantityDifference))
        {
            errors[$"Lines[{lineNo}].Quantity"] = ["Errors.Adjustments.QuantityInvalid"];
        }

        if (line.ConversionFactor <= 0)
        {
            errors[$"Lines[{lineNo}].ConversionFactor"] = ["Errors.Products.FactorInvalid"];
        }

        if (kind == AdjustmentKind.OpeningBalance && line.QuantityDifference < 0)
        {
            errors[$"Lines[{lineNo}].Quantity"] = ["Errors.Adjustments.OpeningMustBePositive"];
        }

        if (line.QuantityDifference > 0 && (line.UnitCost is null || line.UnitCost < 0))
        {
            errors[$"Lines[{lineNo}].UnitCost"] = ["Errors.Adjustments.CostRequiredForIncrease"]; // STK-7
        }

        if (errors.Count > 0)
        {
            return Error.Validation("ADJ-1", "Errors.Validation", errors);
        }

        var quantity = Quantity.Of(line.QuantityDifference);
        return new StockAdjustmentItem
        {
            LineNo = lineNo,
            ProductId = line.ProductId,
            LocationId = line.LocationId,
            UnitId = line.UnitId,
            ConversionFactor = line.ConversionFactor,
            QuantityDifference = quantity,
            BaseQuantityDifference = quantity.ToBase(line.ConversionFactor),
            UnitCost = line.QuantityDifference > 0 ? Cost.Of(line.UnitCost!.Value) : null,
            Notes = string.IsNullOrWhiteSpace(line.Notes) ? null : line.Notes.Trim(),
        };
    }
}
