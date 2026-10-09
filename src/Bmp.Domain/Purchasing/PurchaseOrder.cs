using Bmp.Domain.Common;

namespace Bmp.Domain.Purchasing;

/// <summary>PUR-1: Draft → Approved → PartiallyReceived → Received → Closed, or Cancelled.</summary>
public enum PurchaseOrderStatus
{
    Draft,
    Approved,
    PartiallyReceived,
    Received,
    Closed,
    Cancelled,
}

/// <summary>An order line as entered: the quantity and cost are in the document unit; the base quantity is derived from the factor.</summary>
public sealed record PurchaseOrderLineInput(Guid ProductId, Guid UnitId, decimal ConversionFactor, decimal Quantity, decimal UnitCost);

/// <summary>
/// ERD §7 (purchasing.PurchaseOrder), PUR-1, ROL-5. A non-binding request to a supplier: it has no stock or accounting
/// effect. Receiving is recorded when a purchase invoice that points at the order line is posted (PUR-3).
/// </summary>
public sealed class PurchaseOrder : TenantEntity, IHasRowVersion, IAudited, IBranchScoped
{
    private readonly List<PurchaseOrderItem> _items = [];

    private PurchaseOrder()
    {
        Number = string.Empty;
    }

    public string Number { get; private set; }

    public Guid BranchId { get; private set; }

    public Guid SupplierId { get; private set; }

    /// <summary>Where the goods are expected; optional.</summary>
    public Guid? WarehouseId { get; private set; }

    public PurchaseOrderStatus Status { get; private set; }

    public DateOnly OrderDate { get; private set; }

    public DateOnly? ExpectedDate { get; private set; }

    public string? Notes { get; private set; }

    /// <summary>Σ line amounts: an estimate, with no tax (PUR-1).</summary>
    public Money Subtotal { get; private set; }

    public DateTime? ApprovedAtUtc { get; private set; }

    public Guid? ApprovedBy { get; private set; }

    public IReadOnlyCollection<PurchaseOrderItem> Items => _items;

    public byte[] RowVersion { get; private set; } = [];

    public static Result<PurchaseOrder> Create(
        string number, Guid branchId, Guid supplierId, Guid? warehouseId, DateOnly orderDate, DateOnly? expectedDate, string? notes,
        IReadOnlyList<PurchaseOrderLineInput> lines)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(number);
        if (supplierId == Guid.Empty || branchId == Guid.Empty)
        {
            throw new DomainException("An order belongs to a supplier and a branch.");
        }

        var order = new PurchaseOrder { Number = number, BranchId = branchId, SupplierId = supplierId, Status = PurchaseOrderStatus.Draft };
        var set = order.SetContent(warehouseId, orderDate, expectedDate, notes, lines);
        return set.IsFailure ? set.Error : order;
    }

    public Result Revise(Guid? warehouseId, DateOnly orderDate, DateOnly? expectedDate, string? notes, IReadOnlyList<PurchaseOrderLineInput> lines) =>
        Status != PurchaseOrderStatus.Draft ? Error.BusinessRule("PUR-1", "Errors.PurchaseOrders.NotDraft") : SetContent(warehouseId, orderDate, expectedDate, notes, lines);

    /// <summary>ROL-5: a different user from the creator, unless the Activity allows self-approval.</summary>
    public Result Approve(Guid approverId, Guid creatorId, bool allowSelfApproval, DateTime utcNow)
    {
        if (Status != PurchaseOrderStatus.Draft)
        {
            return Error.BusinessRule("PUR-1", "Errors.PurchaseOrders.NotDraft");
        }

        if (_items.Count == 0)
        {
            return Error.BusinessRule("PUR-1", "Errors.PurchaseOrders.NoLines");
        }

        if (approverId == creatorId && !allowSelfApproval)
        {
            return Error.BusinessRule("ROL-5", "Errors.PurchaseOrders.SelfApproval");
        }

        Status = PurchaseOrderStatus.Approved;
        ApprovedAtUtc = utcNow;
        ApprovedBy = approverId;
        return Result.Success();
    }

    /// <summary>A Draft, or an Approved order that nothing has been received against.</summary>
    public Result Cancel()
    {
        if (Status is not (PurchaseOrderStatus.Draft or PurchaseOrderStatus.Approved) || _items.Any(i => i.ReceivedQuantity.IsPositive))
        {
            return Error.BusinessRule("PUR-1", "Errors.PurchaseOrders.CannotCancel");
        }

        Status = PurchaseOrderStatus.Cancelled;
        return Result.Success();
    }

    /// <summary>Closes an order for good, leaving any unreceived quantity unreceived.</summary>
    public Result Close()
    {
        if (Status is not (PurchaseOrderStatus.PartiallyReceived or PurchaseOrderStatus.Received))
        {
            return Error.BusinessRule("PUR-1", "Errors.PurchaseOrders.CannotClose");
        }

        Status = PurchaseOrderStatus.Closed;
        return Result.Success();
    }

    /// <summary>
    /// PUR-3: stock arrived against a line (base units). An order can be received only once approved, never beyond the
    /// ordered quantity, and its status follows the lines.
    /// </summary>
    public Result Receive(Guid itemId, Quantity baseQuantity)
    {
        if (Status is not (PurchaseOrderStatus.Approved or PurchaseOrderStatus.PartiallyReceived))
        {
            return Error.BusinessRule("PUR-1", "Errors.PurchaseOrders.NotReceivable");
        }

        var item = _items.SingleOrDefault(i => i.Id == itemId);
        if (item is null)
        {
            return Error.NotFound("PUR-1", "Errors.PurchaseOrders.LineNotFound");
        }

        var received = item.Receive(baseQuantity);
        if (received.IsFailure)
        {
            return received;
        }

        Status = _items.All(i => i.ReceivedQuantity >= i.BaseQuantity) ? PurchaseOrderStatus.Received : PurchaseOrderStatus.PartiallyReceived;
        return Result.Success();
    }

    private Result SetContent(Guid? warehouseId, DateOnly orderDate, DateOnly? expectedDate, string? notes, IReadOnlyList<PurchaseOrderLineInput> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        if (lines.Count == 0)
        {
            return Error.Validation("PUR-1", "Errors.Validation", new Dictionary<string, string[]> { ["Lines"] = ["Errors.PurchaseOrders.NoLines"] });
        }

        if (expectedDate is { } expected && expected < orderDate)
        {
            return Error.Validation("PUR-1", "Errors.Validation", new Dictionary<string, string[]> { ["ExpectedDate"] = ["Errors.PurchaseOrders.ExpectedBeforeOrder"] });
        }

        var items = new List<PurchaseOrderItem>();
        var lineNo = 1;
        foreach (var line in lines)
        {
            var item = PurchaseOrderItem.Create(lineNo++, line);
            if (item.IsFailure)
            {
                return item.Error;
            }

            items.Add(item.Value);
        }

        WarehouseId = warehouseId;
        OrderDate = orderDate;
        ExpectedDate = expectedDate;
        Notes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim();
        _items.Clear();
        _items.AddRange(items);
        Subtotal = Money.Sum(items.Select(i => i.LineAmount));
        return Result.Success();
    }
}

/// <summary>ERD §7 (purchasing.PurchaseOrderItem).</summary>
public sealed class PurchaseOrderItem : TenantEntity, IAudited
{
    private PurchaseOrderItem()
    {
    }

    public Guid OrderId { get; private set; }

    public int LineNo { get; private set; }

    public Guid ProductId { get; private set; }

    public Guid UnitId { get; private set; }

    public decimal ConversionFactor { get; private set; }

    /// <summary>In the document unit.</summary>
    public Quantity Quantity { get; private set; }

    /// <summary>In the base unit (STK-4); what receiving is counted against.</summary>
    public Quantity BaseQuantity { get; private set; }

    /// <summary>Per document unit.</summary>
    public Cost UnitCost { get; private set; }

    public Money LineAmount { get; private set; }

    /// <summary>Base units received so far; never more than <see cref="BaseQuantity"/>.</summary>
    public Quantity ReceivedQuantity { get; private set; }

    internal static Result<PurchaseOrderItem> Create(int lineNo, PurchaseOrderLineInput line)
    {
        ArgumentNullException.ThrowIfNull(line);
        var errors = new Dictionary<string, string[]>();

        if (line.Quantity <= 0 || !Quantity.HasValidScale(line.Quantity))
        {
            errors[$"Lines[{lineNo}].Quantity"] = ["Errors.PurchaseOrders.QuantityInvalid"];
        }

        if (line.ConversionFactor <= 0)
        {
            errors[$"Lines[{lineNo}].ConversionFactor"] = ["Errors.Products.FactorInvalid"];
        }

        if (line.UnitCost < 0)
        {
            errors[$"Lines[{lineNo}].UnitCost"] = ["Errors.PurchaseOrders.CostInvalid"];
        }

        if (errors.Count > 0)
        {
            return Error.Validation("PUR-1", "Errors.Validation", errors);
        }

        var quantity = Quantity.Of(line.Quantity);
        var cost = Cost.Of(line.UnitCost);
        return new PurchaseOrderItem
        {
            LineNo = lineNo,
            ProductId = line.ProductId,
            UnitId = line.UnitId,
            ConversionFactor = line.ConversionFactor,
            Quantity = quantity,
            BaseQuantity = quantity.ToBase(line.ConversionFactor),
            UnitCost = cost,
            LineAmount = cost.Total(quantity),
        };
    }

    internal Result Receive(Quantity baseQuantity)
    {
        if (!baseQuantity.IsPositive)
        {
            return Error.Validation("PUR-3", "Errors.Validation", new Dictionary<string, string[]> { ["Quantity"] = ["Errors.PurchaseOrders.QuantityInvalid"] });
        }

        if (ReceivedQuantity + baseQuantity > BaseQuantity)
        {
            return Error.BusinessRule("PUR-3", "Errors.PurchaseOrders.OverReceipt");
        }

        ReceivedQuantity += baseQuantity;
        return Result.Success();
    }
}
