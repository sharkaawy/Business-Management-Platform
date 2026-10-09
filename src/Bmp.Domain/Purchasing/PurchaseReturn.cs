using Bmp.Domain.Common;
using Bmp.Domain.Platform;

namespace Bmp.Domain.Purchasing;

public enum PurchaseReturnStatus
{
    Draft,
    Posted,
}

/// <summary>What the user asks to send back: a line of the original invoice and how much of it, in that line's own unit.</summary>
public sealed record PurchaseReturnLineInput(Guid PurchaseInvoiceItemId, Guid? ProductId, string Description, decimal ConversionFactor, decimal Quantity, Guid? LocationId);

/// <summary>What Post works out for one line, from the original invoice's own figures (TAX-9, RET-2).</summary>
public sealed record PurchaseReturnLineAmounts(Guid PurchaseInvoiceItemId, TaxType? TaxType, decimal? TaxRate, Money Net, Money Tax);

/// <summary>
/// ERD §7 (purchasing.PurchaseReturn), PUR-4, TAX-9. Goods going back to the supplier against a posted purchase invoice. Money
/// is never recalculated: each line takes its share of the invoice line's net and tax.
/// </summary>
public sealed class PurchaseReturn : TenantEntity, IHasRowVersion, IAudited, IBranchScoped
{
    private readonly List<PurchaseReturnItem> _items = [];

    private PurchaseReturn()
    {
        Number = string.Empty;
    }

    public string Number { get; private set; }

    public Guid BranchId { get; private set; }

    public Guid PurchaseInvoiceId { get; private set; }

    public Guid SupplierId { get; private set; }

    /// <summary>Where the goods leave from; required when any line is stocked.</summary>
    public Guid? WarehouseId { get; private set; }

    public DateOnly ReturnDate { get; private set; }

    public PurchaseReturnStatus Status { get; private set; }

    public string? Reason { get; private set; }

    public Money Subtotal { get; private set; }

    public Money TaxTotal { get; private set; }

    public Money Total { get; private set; }

    /// <summary>The part of the total that reduced what was still owed on the invoice.</summary>
    public Money CreditApplied { get; private set; }

    /// <summary>The part that could not (the invoice was already paid): supplier credit, to be settled with the supplier ledger.</summary>
    public Money CreditUnapplied { get; private set; }

    public DateTime? PostedAtUtc { get; private set; }

    public Guid? PostedBy { get; private set; }

    public IReadOnlyCollection<PurchaseReturnItem> Items => _items;

    public byte[] RowVersion { get; private set; } = [];

    public static Result<PurchaseReturn> Create(
        string number, Guid branchId, Guid purchaseInvoiceId, Guid supplierId, Guid? warehouseId, DateOnly returnDate, string? reason,
        IReadOnlyList<PurchaseReturnLineInput> lines)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(number);
        var created = new PurchaseReturn
        {
            Number = number,
            BranchId = branchId,
            PurchaseInvoiceId = purchaseInvoiceId,
            SupplierId = supplierId,
            Status = PurchaseReturnStatus.Draft,
        };
        var set = created.SetContent(warehouseId, returnDate, reason, lines);
        return set.IsFailure ? set.Error : created;
    }

    public Result Revise(Guid? warehouseId, DateOnly returnDate, string? reason, IReadOnlyList<PurchaseReturnLineInput> lines) =>
        Status != PurchaseReturnStatus.Draft ? Error.BusinessRule("PUR-2", "Errors.PurchaseReturns.AlreadyPosted") : SetContent(warehouseId, returnDate, reason, lines);

    public Result CanDelete() => Status == PurchaseReturnStatus.Draft ? Result.Success() : Error.BusinessRule("PUR-2", "Errors.PurchaseReturns.AlreadyPosted");

    /// <summary>Freezes the return with the amounts the handler worked out from the invoice.</summary>
    public Result Post(IReadOnlyList<PurchaseReturnLineAmounts> amounts, Money creditApplied, Money creditUnapplied, Guid userId, DateTime utcNow)
    {
        ArgumentNullException.ThrowIfNull(amounts);
        if (Status != PurchaseReturnStatus.Draft)
        {
            return Error.BusinessRule("PUR-2", "Errors.PurchaseReturns.AlreadyPosted");
        }

        foreach (var item in _items)
        {
            item.Freeze(amounts.Single(a => a.PurchaseInvoiceItemId == item.PurchaseInvoiceItemId));
        }

        Subtotal = Money.Sum(_items.Select(i => i.NetAmount));
        TaxTotal = Money.Sum(_items.Select(i => i.TaxAmount));
        Total = Money.Sum(_items.Select(i => i.LineTotal));
        CreditApplied = creditApplied;
        CreditUnapplied = creditUnapplied;
        Status = PurchaseReturnStatus.Posted;
        PostedAtUtc = utcNow;
        PostedBy = userId;
        return Result.Success();
    }

    private Result SetContent(Guid? warehouseId, DateOnly returnDate, string? reason, IReadOnlyList<PurchaseReturnLineInput> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        if (lines.Count == 0)
        {
            return Error.Validation("PUR-4", "Errors.Validation", new Dictionary<string, string[]> { ["Lines"] = ["Errors.PurchaseReturns.NoLines"] });
        }

        if (lines.GroupBy(l => l.PurchaseInvoiceItemId).Any(g => g.Count() > 1))
        {
            return Error.Validation("PUR-4", "Errors.Validation", new Dictionary<string, string[]> { ["Lines"] = ["Errors.PurchaseReturns.DuplicateLine"] });
        }

        var items = new List<PurchaseReturnItem>();
        var lineNo = 1;
        foreach (var line in lines)
        {
            var item = PurchaseReturnItem.Create(lineNo++, line);
            if (item.IsFailure)
            {
                return item.Error;
            }

            items.Add(item.Value);
        }

        WarehouseId = warehouseId;
        ReturnDate = returnDate;
        Reason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
        _items.Clear();
        _items.AddRange(items);
        return Result.Success();
    }
}

/// <summary>ERD §7 (purchasing.PurchaseReturnItem).</summary>
public sealed class PurchaseReturnItem : TenantEntity, IAudited
{
    private PurchaseReturnItem()
    {
        Description = string.Empty;
    }

    public Guid ReturnId { get; private set; }

    public int LineNo { get; private set; }

    public Guid PurchaseInvoiceItemId { get; private set; }

    public Guid? ProductId { get; private set; }

    public string Description { get; private set; }

    public decimal ConversionFactor { get; private set; }

    /// <summary>In the invoice line's unit.</summary>
    public Quantity Quantity { get; private set; }

    /// <summary>In the base unit; what leaves stock (STK-4) and what counts against the invoice line (PUR-4).</summary>
    public Quantity BaseQuantity { get; private set; }

    public Guid? LocationId { get; private set; }

    // Snapshot of the original line's tax at Post (TAX-9).
    public TaxType? TaxType { get; private set; }

    public decimal? TaxRate { get; private set; }

    public Money NetAmount { get; private set; }

    public Money TaxAmount { get; private set; }

    public Money LineTotal { get; private set; }

    internal static Result<PurchaseReturnItem> Create(int lineNo, PurchaseReturnLineInput line)
    {
        ArgumentNullException.ThrowIfNull(line);
        if (line.Quantity <= 0 || !Quantity.HasValidScale(line.Quantity) || line.ConversionFactor <= 0)
        {
            return Error.Validation("PUR-4", "Errors.Validation", new Dictionary<string, string[]> { [$"Lines[{lineNo}].Quantity"] = ["Errors.PurchaseReturns.QuantityInvalid"] });
        }

        var quantity = Quantity.Of(line.Quantity);
        return new PurchaseReturnItem
        {
            LineNo = lineNo,
            PurchaseInvoiceItemId = line.PurchaseInvoiceItemId,
            ProductId = line.ProductId,
            Description = line.Description,
            ConversionFactor = line.ConversionFactor,
            Quantity = quantity,
            BaseQuantity = quantity.ToBase(line.ConversionFactor),
            LocationId = line.LocationId,
        };
    }

    internal void Freeze(PurchaseReturnLineAmounts amounts)
    {
        TaxType = amounts.TaxType;
        TaxRate = amounts.TaxRate;
        NetAmount = amounts.Net;
        TaxAmount = amounts.Tax;
        LineTotal = amounts.Net + amounts.Tax;
    }
}
