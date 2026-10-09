using Bmp.Domain.Common;
using Bmp.Domain.Platform;

namespace Bmp.Domain.Sales;

public enum SalesReturnStatus
{
    Draft,
    Posted,
}

/// <summary>What the user takes back: a line of the original invoice and how much of it, in that line's own unit. A damaged return does not restock (RET-3).</summary>
public sealed record SalesReturnLineInput(
    Guid SalesInvoiceItemId, Guid? ProductId, string Description, decimal ConversionFactor, decimal Quantity, bool Restock, Guid? LocationId);

/// <summary>What Post works out for one line, from the original invoice's own figures (TAX-9, RET-2).</summary>
public sealed record SalesReturnLineAmounts(Guid SalesInvoiceItemId, TaxType? TaxType, decimal? TaxRate, Money Net, Money Tax);

/// <summary>
/// ERD §6 (sales.SalesReturn), RET-1..3, TAX-9. Goods coming back against an issued invoice. Money is never recalculated:
/// each line takes its share of the invoice line's own net and tax.
/// </summary>
public sealed class SalesReturn : TenantEntity, IHasRowVersion, IAudited, IBranchScoped
{
    private readonly List<SalesReturnItem> _items = [];

    private SalesReturn()
    {
        Number = string.Empty;
    }

    public string Number { get; private set; }

    public Guid BranchId { get; private set; }

    public Guid SalesInvoiceId { get; private set; }

    public Guid CustomerId { get; private set; }

    /// <summary>Where restocked goods go back to; required when any line restocks.</summary>
    public Guid? WarehouseId { get; private set; }

    public DateOnly ReturnDate { get; private set; }

    public SalesReturnStatus Status { get; private set; }

    public string? Reason { get; private set; }

    public Money Subtotal { get; private set; }

    public Money TaxTotal { get; private set; }

    public Money Total { get; private set; }

    /// <summary>The part of the total that reduced what the customer still owed on the invoice (RET-5).</summary>
    public Money CreditApplied { get; private set; }

    /// <summary>The part that could not (the invoice was already paid): customer credit, to be applied or refunded.</summary>
    public Money CreditUnapplied { get; private set; }

    public DateTime? PostedAtUtc { get; private set; }

    public Guid? PostedBy { get; private set; }

    public IReadOnlyCollection<SalesReturnItem> Items => _items;

    public byte[] RowVersion { get; private set; } = [];

    public static Result<SalesReturn> Create(
        string number, Guid branchId, Guid salesInvoiceId, Guid customerId, Guid? warehouseId, DateOnly returnDate, string? reason,
        IReadOnlyList<SalesReturnLineInput> lines)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(number);
        var created = new SalesReturn
        {
            Number = number,
            BranchId = branchId,
            SalesInvoiceId = salesInvoiceId,
            CustomerId = customerId,
            Status = SalesReturnStatus.Draft,
        };
        var set = created.SetContent(warehouseId, returnDate, reason, lines);
        return set.IsFailure ? set.Error : created;
    }

    public Result Revise(Guid? warehouseId, DateOnly returnDate, string? reason, IReadOnlyList<SalesReturnLineInput> lines) =>
        Status != SalesReturnStatus.Draft ? Error.BusinessRule("INV-4", "Errors.SalesReturns.AlreadyPosted") : SetContent(warehouseId, returnDate, reason, lines);

    public Result CanDelete() => Status == SalesReturnStatus.Draft ? Result.Success() : Error.BusinessRule("INV-4", "Errors.SalesReturns.AlreadyPosted");

    /// <summary>Freezes the return with the amounts the handler worked out from the invoice.</summary>
    public Result Post(IReadOnlyList<SalesReturnLineAmounts> amounts, Money creditApplied, Money creditUnapplied, Guid userId, DateTime utcNow)
    {
        ArgumentNullException.ThrowIfNull(amounts);
        if (Status != SalesReturnStatus.Draft)
        {
            return Error.BusinessRule("INV-4", "Errors.SalesReturns.AlreadyPosted");
        }

        foreach (var item in _items)
        {
            item.Freeze(amounts.Single(a => a.SalesInvoiceItemId == item.SalesInvoiceItemId));
        }

        Subtotal = Money.Sum(_items.Select(i => i.NetAmount));
        TaxTotal = Money.Sum(_items.Select(i => i.TaxAmount));
        Total = Money.Sum(_items.Select(i => i.LineTotal));
        CreditApplied = creditApplied;
        CreditUnapplied = creditUnapplied;
        Status = SalesReturnStatus.Posted;
        PostedAtUtc = utcNow;
        PostedBy = userId;
        return Result.Success();
    }

    private Result SetContent(Guid? warehouseId, DateOnly returnDate, string? reason, IReadOnlyList<SalesReturnLineInput> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        if (lines.Count == 0)
        {
            return Error.Validation("RET-1", "Errors.Validation", new Dictionary<string, string[]> { ["Lines"] = ["Errors.SalesReturns.NoLines"] });
        }

        if (lines.GroupBy(l => l.SalesInvoiceItemId).Any(g => g.Count() > 1))
        {
            return Error.Validation("RET-1", "Errors.Validation", new Dictionary<string, string[]> { ["Lines"] = ["Errors.SalesReturns.DuplicateLine"] });
        }

        var items = new List<SalesReturnItem>();
        var lineNo = 1;
        foreach (var line in lines)
        {
            var item = SalesReturnItem.Create(lineNo++, line);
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

/// <summary>ERD §6 (sales.SalesReturnItem).</summary>
public sealed class SalesReturnItem : TenantEntity, IAudited
{
    private SalesReturnItem()
    {
        Description = string.Empty;
    }

    public Guid ReturnId { get; private set; }

    public int LineNo { get; private set; }

    public Guid SalesInvoiceItemId { get; private set; }

    public Guid? ProductId { get; private set; }

    public string Description { get; private set; }

    public decimal ConversionFactor { get; private set; }

    /// <summary>In the invoice line's unit.</summary>
    public Quantity Quantity { get; private set; }

    /// <summary>In the base unit; what comes back to stock (STK-4) and what counts against the invoice line (RET-2).</summary>
    public Quantity BaseQuantity { get; private set; }

    /// <summary>False for damaged goods: the refund is made but nothing goes back on the shelf (RET-3).</summary>
    public bool Restock { get; private set; }

    public Guid? LocationId { get; private set; }

    // Snapshot of the original line's tax at Post (TAX-9).
    public TaxType? TaxType { get; private set; }

    public decimal? TaxRate { get; private set; }

    public Money NetAmount { get; private set; }

    public Money TaxAmount { get; private set; }

    public Money LineTotal { get; private set; }

    internal static Result<SalesReturnItem> Create(int lineNo, SalesReturnLineInput line)
    {
        ArgumentNullException.ThrowIfNull(line);
        if (line.Quantity <= 0 || !Quantity.HasValidScale(line.Quantity) || line.ConversionFactor <= 0)
        {
            return Error.Validation("RET-2", "Errors.Validation", new Dictionary<string, string[]> { [$"Lines[{lineNo}].Quantity"] = ["Errors.SalesReturns.QuantityInvalid"] });
        }

        var quantity = Quantity.Of(line.Quantity);
        return new SalesReturnItem
        {
            LineNo = lineNo,
            SalesInvoiceItemId = line.SalesInvoiceItemId,
            ProductId = line.ProductId,
            Description = line.Description,
            ConversionFactor = line.ConversionFactor,
            Quantity = quantity,
            BaseQuantity = quantity.ToBase(line.ConversionFactor),
            Restock = line.Restock,
            LocationId = line.LocationId,
        };
    }

    internal void Freeze(SalesReturnLineAmounts amounts)
    {
        TaxType = amounts.TaxType;
        TaxRate = amounts.TaxRate;
        NetAmount = amounts.Net;
        TaxAmount = amounts.Tax;
        LineTotal = amounts.Net + amounts.Tax;
    }
}
