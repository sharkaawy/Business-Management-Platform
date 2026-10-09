using Bmp.Domain.Common;
using Bmp.Domain.Platform;
using Bmp.Domain.Taxation;

namespace Bmp.Domain.Purchasing;

/// <summary>PUR-2: a Draft is edited freely; a Posted invoice is immutable and corrected with a purchase return.</summary>
public enum PurchaseInvoiceStatus
{
    Draft,
    Posted,
}

/// <summary>
/// A line as entered. A product line is stocked when the product tracks inventory; a line without a product (freight,
/// a service) carries a description and never touches stock. Cost and discount are per document line, before tax unless
/// the Activity enters prices tax-inclusive (TAX-4).
/// </summary>
public sealed record PurchaseInvoiceLineInput(
    Guid? ProductId, string? Description, Guid? UnitId, decimal ConversionFactor, decimal Quantity, decimal UnitCost, decimal DiscountAmount,
    Guid? TaxId, Guid? WarehouseId, Guid? PurchaseOrderItemId);

public sealed record ResolvedTaxRate(TaxType Type, decimal Rate);

/// <summary>Everything Post needs from outside the aggregate, resolved by the handler before it asks (INV-2: validate, number, snapshot, stock).</summary>
public sealed record PurchaseInvoicePostContext(
    long Number,
    string DisplayNumber,
    string SupplierName,
    string? SupplierTaxNumber,
    string? SupplierAddress,
    bool PricesIncludeTax,
    IReadOnlyDictionary<Guid, ResolvedTaxRate> Taxes);

/// <summary>
/// ERD §7 (purchasing.PurchaseInvoice), PUR-2, PUR-3, PUR-5, TAX-5..7. The aggregate owns the document's rules and its
/// arithmetic; the handler does the I/O around it (numbers, stock, order receipts).
/// </summary>
public sealed class PurchaseInvoice : TenantEntity, IHasRowVersion, IAudited, IBranchScoped
{
    private readonly List<PurchaseInvoiceItem> _items = [];

    private PurchaseInvoice()
    {
        Series = string.Empty;
        SupplierInvoiceNumber = string.Empty;
    }

    public Guid BranchId { get; private set; }

    /// <summary>NUM-1. Empty unless the Activity runs several series.</summary>
    public string Series { get; private set; }

    /// <summary>The gapless counter value (NUM-2); null while a Draft.</summary>
    public long? Number { get; private set; }

    /// <summary>For example <c>PINV-000042</c>; null while a Draft.</summary>
    public string? DisplayNumber { get; private set; }

    public Guid SupplierId { get; private set; }

    /// <summary>The supplier's own number for this invoice. Unique per supplier (PUR-5).</summary>
    public string SupplierInvoiceNumber { get; private set; }

    public DateOnly SupplierInvoiceDate { get; private set; }

    /// <summary>Default warehouse of the lines; a line may name another.</summary>
    public Guid? WarehouseId { get; private set; }

    public Guid? PurchaseOrderId { get; private set; }

    public PurchaseInvoiceStatus Status { get; private set; }

    public DateOnly InvoiceDate { get; private set; }

    public DateOnly DueDate { get; private set; }

    public string? Notes { get; private set; }

    // Snapshots taken at Post (E-8): nothing here is recomputed from master data afterwards.
    public string? SupplierName { get; private set; }

    public string? SupplierTaxNumber { get; private set; }

    public string? SupplierAddress { get; private set; }

    public bool PricesIncludeTax { get; private set; }

    public Money Subtotal { get; private set; }

    public Money DiscountTotal { get; private set; }

    public Money TaxableTotal { get; private set; }

    public Money ZeroRatedTotal { get; private set; }

    public Money ExemptTotal { get; private set; }

    /// <summary>Input tax (TAX-10).</summary>
    public Money TaxTotal { get; private set; }

    public Money Total { get; private set; }

    /// <summary>Maintained only by payment posting, never edited (INV-10).</summary>
    public Money PaidAmount { get; private set; }

    public Money CreditedAmount { get; private set; }

    /// <summary>Σ of the posted purchase returns against this invoice (PUR-4). Also changes on every return, which makes the invoice row the lock two returns meet at.</summary>
    public Money ReturnedTotal { get; private set; }

    public int ReturnCount { get; private set; }

    public Money Balance => Total - PaidAmount - CreditedAmount;

    public DateTime? PostedAtUtc { get; private set; }

    public Guid? PostedBy { get; private set; }

    public IReadOnlyCollection<PurchaseInvoiceItem> Items => _items;

    public byte[] RowVersion { get; private set; } = [];

    public static Result<PurchaseInvoice> Create(
        Guid branchId, Guid supplierId, string supplierInvoiceNumber, DateOnly supplierInvoiceDate, DateOnly invoiceDate, DateOnly dueDate,
        Guid? warehouseId, Guid? purchaseOrderId, string? notes, IReadOnlyList<PurchaseInvoiceLineInput> lines)
    {
        if (branchId == Guid.Empty || supplierId == Guid.Empty)
        {
            throw new DomainException("An invoice belongs to a supplier and a branch.");
        }

        var invoice = new PurchaseInvoice { BranchId = branchId, SupplierId = supplierId, Status = PurchaseInvoiceStatus.Draft };
        var set = invoice.SetContent(supplierInvoiceNumber, supplierInvoiceDate, invoiceDate, dueDate, warehouseId, purchaseOrderId, notes, lines);
        return set.IsFailure ? set.Error : invoice;
    }

    public Result Revise(
        string supplierInvoiceNumber, DateOnly supplierInvoiceDate, DateOnly invoiceDate, DateOnly dueDate, Guid? warehouseId, Guid? purchaseOrderId,
        string? notes, IReadOnlyList<PurchaseInvoiceLineInput> lines) =>
        Status != PurchaseInvoiceStatus.Draft
            ? Error.BusinessRule("PUR-2", "Errors.PurchaseInvoices.Immutable")
            : SetContent(supplierInvoiceNumber, supplierInvoiceDate, invoiceDate, dueDate, warehouseId, purchaseOrderId, notes, lines);

    /// <summary>PUR-2: only a Draft can be thrown away.</summary>
    public Result CanDelete() => Status == PurchaseInvoiceStatus.Draft ? Result.Success() : Error.BusinessRule("PUR-2", "Errors.PurchaseInvoices.Immutable");

    /// <summary>
    /// Freezes the invoice: taxes are worked out line by line from the resolved rates (TAX-5) and copied onto each line with
    /// the supplier's details (TAX-6, E-8). After this the document never changes (PUR-2).
    /// </summary>
    public Result Post(PurchaseInvoicePostContext context, Guid userId, DateTime utcNow)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (Status != PurchaseInvoiceStatus.Draft)
        {
            return Error.BusinessRule("PUR-2", "Errors.PurchaseInvoices.AlreadyPosted");
        }

        if (_items.Count == 0)
        {
            return Error.BusinessRule("INV-2", "Errors.PurchaseInvoices.NoLines");
        }

        var taxed = new List<TaxedLine>();
        foreach (var item in _items)
        {
            var tax = item.TaxId is { } id && context.Taxes.TryGetValue(id, out var resolved) ? resolved : null;
            if (tax is null)
            {
                return Error.BusinessRule("TAX-1", "Errors.PurchaseInvoices.TaxRequired");
            }

            var line = item.Freeze(tax, context.PricesIncludeTax);
            if (line.IsFailure)
            {
                return line.Error;
            }

            taxed.Add(line.Value);
        }

        var totals = TaxCalculator.Summarize(taxed);
        Subtotal = Money.Sum(_items.Select(i => i.GrossAmount));
        DiscountTotal = Money.Sum(_items.Select(i => i.DiscountAmount));
        TaxableTotal = totals.TaxableTotal;
        ZeroRatedTotal = totals.ZeroRatedTotal;
        ExemptTotal = totals.ExemptTotal;
        TaxTotal = totals.TaxTotal;
        Total = totals.Total;

        Number = context.Number;
        DisplayNumber = context.DisplayNumber;
        SupplierName = context.SupplierName;
        SupplierTaxNumber = context.SupplierTaxNumber;
        SupplierAddress = context.SupplierAddress;
        PricesIncludeTax = context.PricesIncludeTax;
        Status = PurchaseInvoiceStatus.Posted;
        PostedAtUtc = utcNow;
        PostedBy = userId;
        return Result.Success();
    }

    /// <summary>PAY-7, PAY-8: gives back money a reversed allocation had settled. Only payment reversal calls this.</summary>
    public Result ReversePayment(Money amount)
    {
        if (amount.Amount <= 0 || amount > PaidAmount)
        {
            return Error.BusinessRule("PAY-7", "Errors.Payments.ExceedsPaid");
        }

        PaidAmount -= amount;
        return Result.Success();
    }

    /// <summary>PAY-4, PAY-6, INV-10: a payment allocation settles part of what is owed to the supplier. It cannot exceed the balance; only payment posting calls this.</summary>
    public Result ApplyPayment(Money amount)
    {
        if (Status != PurchaseInvoiceStatus.Posted)
        {
            return Error.BusinessRule("PAY-6", "Errors.Payments.InvoiceNotOpen");
        }

        if (amount.Amount <= 0 || amount > Balance)
        {
            return Error.BusinessRule("PAY-6", "Errors.Payments.ExceedsBalance");
        }

        PaidAmount += amount;
        return Result.Success();
    }

    /// <summary>
    /// PUR-4: books a return against the invoice. No line may go past purchased minus returned. The amount first reduces what
    /// is still owed on the invoice; whatever is left over (the invoice was already paid) is returned to the caller as
    /// unapplied supplier credit. Changing the invoice row is what makes two returns of the same goods meet at the row version.
    /// </summary>
    public Result<Money> RegisterReturn(IReadOnlyList<(Guid ItemId, Quantity BaseQuantity)> lines, Money total)
    {
        ArgumentNullException.ThrowIfNull(lines);
        if (Status != PurchaseInvoiceStatus.Posted)
        {
            return Error.BusinessRule("PUR-4", "Errors.PurchaseReturns.InvoiceNotPosted");
        }

        foreach (var (itemId, quantity) in lines)
        {
            var item = _items.SingleOrDefault(i => i.Id == itemId);
            if (item is null)
            {
                return Error.NotFound("PUR-4", "Errors.PurchaseReturns.LineNotOnInvoice");
            }

            var returned = item.ReturnBase(quantity);
            if (returned.IsFailure)
            {
                return returned.Error;
            }
        }

        var owed = Money.Max(Balance, Money.Zero);
        var applied = Money.Min(total, owed);
        CreditedAmount += applied;
        ReturnedTotal += total;
        ReturnCount++;
        return total - applied;
    }

    private Result SetContent(
        string supplierInvoiceNumber, DateOnly supplierInvoiceDate, DateOnly invoiceDate, DateOnly dueDate, Guid? warehouseId, Guid? purchaseOrderId,
        string? notes, IReadOnlyList<PurchaseInvoiceLineInput> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var errors = new Dictionary<string, string[]>();

        if (string.IsNullOrWhiteSpace(supplierInvoiceNumber) || supplierInvoiceNumber.Trim().Length > 50)
        {
            errors["SupplierInvoiceNumber"] = ["Errors.PurchaseInvoices.SupplierInvoiceNumberInvalid"];
        }

        if (dueDate < invoiceDate)
        {
            errors["DueDate"] = ["Errors.PurchaseInvoices.DueBeforeInvoice"]; // INV-11
        }

        if (lines.Count == 0)
        {
            errors["Lines"] = ["Errors.PurchaseInvoices.NoLines"];
        }

        if (errors.Count > 0)
        {
            return Error.Validation("PUR-1", "Errors.Validation", errors);
        }

        var items = new List<PurchaseInvoiceItem>();
        var lineNo = 1;
        foreach (var line in lines)
        {
            var item = PurchaseInvoiceItem.Create(lineNo++, line);
            if (item.IsFailure)
            {
                return item.Error;
            }

            items.Add(item.Value);
        }

        SupplierInvoiceNumber = supplierInvoiceNumber.Trim();
        SupplierInvoiceDate = supplierInvoiceDate;
        InvoiceDate = invoiceDate;
        DueDate = dueDate;
        WarehouseId = warehouseId;
        PurchaseOrderId = purchaseOrderId;
        Notes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim();
        _items.Clear();
        _items.AddRange(items);
        return Result.Success();
    }
}

/// <summary>ERD §7 (purchasing.PurchaseInvoiceItem).</summary>
public sealed class PurchaseInvoiceItem : TenantEntity, IAudited
{
    private PurchaseInvoiceItem()
    {
        Description = string.Empty;
    }

    public Guid PurchaseInvoiceId { get; private set; }

    public int LineNo { get; private set; }

    /// <summary>Null for a line that is not a product (freight, a service).</summary>
    public Guid? ProductId { get; private set; }

    public string Description { get; private set; }

    /// <summary>Overrides the invoice's warehouse for this line.</summary>
    public Guid? WarehouseId { get; private set; }

    public Guid? UnitId { get; private set; }

    public decimal ConversionFactor { get; private set; }

    /// <summary>In the document unit.</summary>
    public Quantity Quantity { get; private set; }

    /// <summary>In the base unit (STK-4).</summary>
    public Quantity BaseQuantity { get; private set; }

    /// <summary>Per document unit, as entered.</summary>
    public Cost UnitCost { get; private set; }

    public Money DiscountAmount { get; private set; }

    public Guid? TaxId { get; private set; }

    public Guid? PurchaseOrderItemId { get; private set; }

    // Snapshot at Post (TAX-6).
    public TaxType? TaxType { get; private set; }

    public decimal? TaxRate { get; private set; }

    /// <summary>Quantity × cost, before discount, as entered.</summary>
    public Money GrossAmount { get; private set; }

    /// <summary>After discount, excluding tax.</summary>
    public Money NetAmount { get; private set; }

    public Money TaxAmount { get; private set; }

    public Money LineTotal { get; private set; }

    /// <summary>What one base unit cost when it entered stock: net amount ÷ base quantity. Set at Post for stocked lines.</summary>
    public Cost? StockUnitCost { get; private set; }

    /// <summary>Base units already returned to the supplier (PUR-4); never more than <see cref="BaseQuantity"/>.</summary>
    public Quantity ReturnedQuantity { get; private set; }

    internal static Result<PurchaseInvoiceItem> Create(int lineNo, PurchaseInvoiceLineInput line)
    {
        ArgumentNullException.ThrowIfNull(line);
        var errors = new Dictionary<string, string[]>();
        var prefix = $"Lines[{lineNo}]";

        if (line.Quantity <= 0 || !Quantity.HasValidScale(line.Quantity))
        {
            errors[$"{prefix}.Quantity"] = ["Errors.PurchaseInvoices.QuantityInvalid"];
        }

        if (line.UnitCost < 0)
        {
            errors[$"{prefix}.UnitCost"] = ["Errors.PurchaseInvoices.CostInvalid"];
        }

        if (line.DiscountAmount < 0)
        {
            errors[$"{prefix}.Discount"] = ["Errors.PurchaseInvoices.DiscountInvalid"];
        }

        if (line.ProductId is null)
        {
            if (string.IsNullOrWhiteSpace(line.Description))
            {
                errors[$"{prefix}.Description"] = ["Errors.Required"];
            }
        }
        else if (line.UnitId is null || line.ConversionFactor <= 0)
        {
            errors[$"{prefix}.Unit"] = ["Errors.PurchaseInvoices.UnitRequired"];
        }

        if (errors.Count > 0)
        {
            return Error.Validation("PUR-1", "Errors.Validation", errors);
        }

        var quantity = Quantity.Of(line.Quantity);
        var cost = Cost.Of(line.UnitCost);
        var factor = line.ProductId is null ? 1m : line.ConversionFactor;
        var gross = cost.Total(quantity);
        var discount = Money.Of(line.DiscountAmount);
        if (discount > gross)
        {
            return Error.Validation("INV-8", "Errors.Validation", new Dictionary<string, string[]> { [$"{prefix}.Discount"] = ["Errors.Tax.DiscountExceedsLine"] });
        }

        return new PurchaseInvoiceItem
        {
            LineNo = lineNo,
            ProductId = line.ProductId,
            Description = string.IsNullOrWhiteSpace(line.Description) ? string.Empty : line.Description.Trim(),
            WarehouseId = line.WarehouseId,
            UnitId = line.ProductId is null ? null : line.UnitId,
            ConversionFactor = factor,
            Quantity = quantity,
            BaseQuantity = quantity.ToBase(factor),
            UnitCost = cost,
            DiscountAmount = discount,
            TaxId = line.TaxId,
            PurchaseOrderItemId = line.PurchaseOrderItemId,
            GrossAmount = gross,
        };
    }

    /// <summary>The product line's description is its product name at the time (set by the handler on a product line).</summary>
    public void DescribeAs(string description) => Description = description;

    /// <summary>PUR-4: the quantity that can still go back.</summary>
    public Quantity Returnable => BaseQuantity - ReturnedQuantity;

    internal Result ReturnBase(Quantity baseQuantity)
    {
        if (!baseQuantity.IsPositive)
        {
            return Error.Validation("PUR-4", "Errors.Validation", new Dictionary<string, string[]> { ["Quantity"] = ["Errors.PurchaseReturns.QuantityInvalid"] });
        }

        if (baseQuantity > Returnable)
        {
            return Error.BusinessRule("PUR-4", "Errors.PurchaseReturns.ExceedsPurchased");
        }

        ReturnedQuantity += baseQuantity;
        return Result.Success();
    }

    /// <summary>
    /// TAX-9, RET-2: a return takes back the original line's own net and tax in proportion, never a fresh calculation. The
    /// final unit takes whatever is left, so rounding can never leave a fils behind or give one back twice.
    /// </summary>
    public (Money Net, Money Tax) ProportionOf(Quantity baseQuantity, Money alreadyReturnedNet, Money alreadyReturnedTax)
    {
        if (baseQuantity == Returnable)
        {
            return (NetAmount - alreadyReturnedNet, TaxAmount - alreadyReturnedTax);
        }

        var ratio = baseQuantity.Value / BaseQuantity.Value;
        return (NetAmount.Multiply(ratio), TaxAmount.Multiply(ratio));
    }

    /// <summary>Works out this line's tax and copies the rate onto it (TAX-5, TAX-6).</summary>
    internal Result<TaxedLine> Freeze(ResolvedTaxRate tax, bool pricesIncludeTax)
    {
        var taxed = TaxCalculator.Calculate(GrossAmount - DiscountAmount, tax.Type, tax.Rate, pricesIncludeTax);
        if (taxed.IsFailure)
        {
            return taxed;
        }

        TaxType = tax.Type;
        TaxRate = tax.Rate;
        NetAmount = taxed.Value.Net;
        TaxAmount = taxed.Value.Tax;
        LineTotal = taxed.Value.Total;
        StockUnitCost = ProductId is not null && BaseQuantity.IsPositive && NetAmount.Amount > 0 ? Cost.PerUnit(NetAmount, BaseQuantity) : Cost.Zero;
        return taxed;
    }
}
