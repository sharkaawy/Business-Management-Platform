using Bmp.Domain.Common;
using Bmp.Domain.Platform;
using Bmp.Domain.Purchasing;
using Bmp.Domain.Taxation;

namespace Bmp.Domain.Sales;

/// <summary>INV-1, INV-4, INV-6: a Draft is free; an Issued invoice is frozen; a Cancelled one keeps its number.</summary>
public enum SalesInvoiceStatus
{
    Draft,
    Issued,
    PartiallyPaid,
    Paid,
    Cancelled,
}

public static class SalesInvoiceStatuses
{
    /// <summary>An invoice that was issued and not cancelled: it still takes returns, credit and (while it owes) payments.</summary>
    public static bool IsLive(this SalesInvoiceStatus status) => status is SalesInvoiceStatus.Issued or SalesInvoiceStatus.PartiallyPaid or SalesInvoiceStatus.Paid;

    /// <summary>Issued or partly paid: the states in which an invoice can be overdue (INV-10, derived).</summary>
    public static bool IsOpen(this SalesInvoiceStatus status) => status is SalesInvoiceStatus.Issued or SalesInvoiceStatus.PartiallyPaid;
}

/// <summary>
/// A line as entered. A product line is stocked when the product tracks inventory; a line without a product (delivery, a
/// service) carries a description and never touches stock. Price and discount are per document line, before tax unless the
/// Activity enters prices tax-inclusive (TAX-4).
/// </summary>
public sealed record SalesInvoiceLineInput(
    Guid? ProductId, string? Description, Guid? UnitId, decimal ConversionFactor, decimal Quantity, decimal UnitPrice, decimal DiscountAmount,
    Guid? TaxId, Guid? WarehouseId, Guid? TaxExemptionReasonId = null);

/// <summary>Everything Issue needs from outside the aggregate, resolved by the handler before it asks (INV-2: validate, number, snapshot, stock).</summary>
public sealed record SalesInvoiceIssueContext(
    long Number,
    string DisplayNumber,
    string CustomerName,
    string? CustomerTaxNumber,
    string? CustomerAddress,
    bool PricesIncludeTax,
    IReadOnlyDictionary<Guid, ResolvedTaxRate> Taxes,
    IReadOnlyDictionary<Guid, ExemptionWording>? ExemptionReasons = null);

/// <summary>TAX-3: an exemption reason's wording in both languages, so a print can show the one it is printed in.</summary>
public sealed record ExemptionWording(string Text, string? TextAr);

/// <summary>ERD §6 (sales.Invoice), INV-1..12, TAX-4..7. The aggregate owns the document's rules and arithmetic; the handler does the I/O around it.</summary>
public sealed class SalesInvoice : TenantEntity, IHasRowVersion, IAudited, IBranchScoped
{
    private readonly List<SalesInvoiceItem> _items = [];

    private SalesInvoice()
    {
        Series = string.Empty;
    }

    public Guid BranchId { get; private set; }

    /// <summary>NUM-1. Empty unless the Activity runs several series.</summary>
    public string Series { get; private set; }

    /// <summary>The gapless counter value (INV-3); null while a Draft.</summary>
    public long? Number { get; private set; }

    /// <summary>For example <c>INV-000042</c>; null while a Draft.</summary>
    public string? DisplayNumber { get; private set; }

    public Guid CustomerId { get; private set; }

    /// <summary>Default warehouse of the lines; a line may name another (INV-9).</summary>
    public Guid? WarehouseId { get; private set; }

    public SalesInvoiceStatus Status { get; private set; }

    public DateOnly InvoiceDate { get; private set; }

    public DateOnly DueDate { get; private set; }

    public string? Notes { get; private set; }

    // Snapshots taken at Issue (INV-7): nothing here is recomputed from master data afterwards.
    public string? CustomerName { get; private set; }

    public string? CustomerTaxNumber { get; private set; }

    public string? CustomerAddress { get; private set; }

    public bool PricesIncludeTax { get; private set; }

    public Money Subtotal { get; private set; }

    public Money DiscountTotal { get; private set; }

    public Money TaxableTotal { get; private set; }

    public Money ZeroRatedTotal { get; private set; }

    public Money ExemptTotal { get; private set; }

    /// <summary>Output tax (TAX-10).</summary>
    public Money TaxTotal { get; private set; }

    public Money Total { get; private set; }

    /// <summary>Maintained only by payment posting, never edited (INV-10).</summary>
    public Money PaidAmount { get; private set; }

    /// <summary>Σ of credit notes applied to the invoice (INV-10).</summary>
    public Money CreditedAmount { get; private set; }

    /// <summary>Σ of the posted sales returns against this invoice (RET-2). Changes on every return, so two returns of the same goods meet at the row version.</summary>
    public Money ReturnedTotal { get; private set; }

    public int ReturnCount { get; private set; }

    /// <summary>Σ of the price-adjustment credit notes (RET-4). With <see cref="ReturnedTotal"/> it never exceeds <see cref="Total"/>.</summary>
    public Money AdjustedTotal { get; private set; }

    public Money Balance => Total - PaidAmount - CreditedAmount;

    public DateTime? IssuedAtUtc { get; private set; }

    public Guid? IssuedBy { get; private set; }

    public DateTime? CancelledAtUtc { get; private set; }

    public Guid? CancelledBy { get; private set; }

    public string? CancelReason { get; private set; }

    public IReadOnlyCollection<SalesInvoiceItem> Items => _items;

    public byte[] RowVersion { get; private set; } = [];

    public static Result<SalesInvoice> Create(
        Guid branchId, Guid customerId, DateOnly invoiceDate, DateOnly dueDate, Guid? warehouseId, string? notes, IReadOnlyList<SalesInvoiceLineInput> lines)
    {
        if (branchId == Guid.Empty || customerId == Guid.Empty)
        {
            throw new DomainException("An invoice belongs to a customer and a branch.");
        }

        var invoice = new SalesInvoice { BranchId = branchId, CustomerId = customerId, Status = SalesInvoiceStatus.Draft };
        var set = invoice.SetContent(invoiceDate, dueDate, warehouseId, notes, lines);
        return set.IsFailure ? set.Error : invoice;
    }

    public Result Revise(DateOnly invoiceDate, DateOnly dueDate, Guid? warehouseId, string? notes, IReadOnlyList<SalesInvoiceLineInput> lines) =>
        Status != SalesInvoiceStatus.Draft
            ? Error.BusinessRule("INV-4", "Errors.SalesInvoices.Immutable")
            : SetContent(invoiceDate, dueDate, warehouseId, notes, lines);

    /// <summary>INV-1, INV-4: only a Draft can be thrown away.</summary>
    public Result CanDelete() => Status == SalesInvoiceStatus.Draft ? Result.Success() : Error.BusinessRule("INV-4", "Errors.SalesInvoices.Immutable");

    /// <summary>
    /// INV-2, INV-7: works the taxes out line by line from the resolved rates (TAX-5), copies them onto each line with the
    /// customer's details and freezes the document. After this only notes may change (INV-4).
    /// </summary>
    public Result Issue(SalesInvoiceIssueContext context, Guid userId, DateTime utcNow)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (Status != SalesInvoiceStatus.Draft)
        {
            return Error.BusinessRule("INV-4", "Errors.SalesInvoices.AlreadyIssued");
        }

        if (_items.Count == 0)
        {
            return Error.BusinessRule("INV-2", "Errors.SalesInvoices.NoLines");
        }

        var taxed = new List<TaxedLine>();
        foreach (var item in _items)
        {
            var tax = item.TaxId is { } id && context.Taxes.TryGetValue(id, out var resolved) ? resolved : null;
            if (tax is null)
            {
                return Error.BusinessRule("TAX-1", "Errors.SalesInvoices.TaxRequired");
            }

            // TAX-3: an exempt line says why it is exempt, and the wording is copied onto it (INV-7).
            ExemptionWording? reason = null;
            if (tax.Type == TaxType.Exempt
                && (item.TaxExemptionReasonId is not { } reasonId || context.ExemptionReasons is null || !context.ExemptionReasons.TryGetValue(reasonId, out reason)))
            {
                return Error.Validation(
                    "TAX-3", "Errors.Validation",
                    new Dictionary<string, string[]> { [$"Lines[{item.LineNo}].ExemptionReason"] = ["Errors.Tax.ExemptionReasonRequired"] });
            }

            var line = item.Freeze(tax, context.PricesIncludeTax, reason);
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
        CustomerName = context.CustomerName;
        CustomerTaxNumber = context.CustomerTaxNumber;
        CustomerAddress = context.CustomerAddress;
        PricesIncludeTax = context.PricesIncludeTax;
        Status = SalesInvoiceStatus.Issued;
        IssuedAtUtc = utcNow;
        IssuedBy = userId;
        return Result.Success();
    }

    /// <summary>
    /// INV-6: only an Issued invoice with nothing paid, credited or returned against it can be cancelled, and a reason is
    /// mandatory. The number stays; the handler reverses the stock.
    /// </summary>
    public Result Cancel(string? reason, Guid userId, DateTime utcNow)
    {
        if (!Status.IsLive())
        {
            return Error.BusinessRule("INV-6", "Errors.SalesInvoices.NotIssued");
        }

        if (string.IsNullOrWhiteSpace(reason) || reason.Trim().Length > 500)
        {
            return Error.Validation("INV-6", "Errors.Validation", new Dictionary<string, string[]> { ["Reason"] = ["Errors.SalesInvoices.ReasonRequired"] });
        }

        if (PaidAmount.Amount > 0 || CreditedAmount.Amount > 0 || ReturnCount > 0)
        {
            return Error.BusinessRule("INV-6", "Errors.SalesInvoices.HasSettlements");
        }

        Status = SalesInvoiceStatus.Cancelled;
        CancelReason = reason.Trim();
        CancelledAtUtc = utcNow;
        CancelledBy = userId;
        return Result.Success();
    }

    /// <summary>
    /// RET-1, RET-2, RET-5: books a return against the invoice. No line may go past invoiced minus returned. The amount first
    /// reduces what the customer still owes; whatever is left over (the invoice was already paid) comes back as unapplied
    /// customer credit. Changing the invoice row makes two returns of the same goods meet at its row version.
    /// </summary>
    public Result<Money> RegisterReturn(IReadOnlyList<(Guid ItemId, Quantity BaseQuantity)> lines, Money total)
    {
        ArgumentNullException.ThrowIfNull(lines);
        if (!Status.IsLive())
        {
            return Error.BusinessRule("RET-1", "Errors.SalesReturns.InvoiceNotIssued");
        }

        foreach (var (itemId, quantity) in lines)
        {
            var item = _items.SingleOrDefault(i => i.Id == itemId);
            if (item is null)
            {
                return Error.NotFound("RET-1", "Errors.SalesReturns.LineNotOnInvoice");
            }

            var returned = item.ReturnBase(quantity);
            if (returned.IsFailure)
            {
                return returned.Error;
            }
        }

        if (ReturnedTotal + AdjustedTotal + total > Total)
        {
            return Error.BusinessRule("RET-4", "Errors.CreditNotes.ExceedsInvoice");
        }

        var owed = Money.Max(Balance, Money.Zero);
        var applied = Money.Min(total, owed);
        CreditedAmount += applied;
        RefreshPaymentStatus();
        ReturnedTotal += total;
        ReturnCount++;
        return total - applied;
    }

    /// <summary>
    /// RET-4, RET-5: a price adjustment with no goods. Together with the returns it can never credit more than the invoice was
    /// worth. Like a return it first reduces the balance, and the excess comes back as unapplied customer credit.
    /// </summary>
    public Result<Money> RegisterAdjustment(Money total)
    {
        if (!Status.IsLive())
        {
            return Error.BusinessRule("RET-1", "Errors.SalesReturns.InvoiceNotIssued");
        }

        if (total.Amount <= 0)
        {
            return Error.Validation("RET-4", "Errors.Validation", new Dictionary<string, string[]> { ["Amount"] = ["Errors.CreditNotes.AmountInvalid"] });
        }

        if (ReturnedTotal + AdjustedTotal + total > Total)
        {
            return Error.BusinessRule("RET-4", "Errors.CreditNotes.ExceedsInvoice");
        }

        var applied = Money.Min(total, Money.Max(Balance, Money.Zero));
        CreditedAmount += applied;
        RefreshPaymentStatus();
        AdjustedTotal += total;
        return total - applied;
    }

    /// <summary>RET-5: settles part of the balance with the customer's own credit. It cannot exceed what is still owed.</summary>
    public Result ApplyCredit(Money amount)
    {
        if (!Status.IsLive())
        {
            return Error.BusinessRule("RET-5", "Errors.CustomerCredit.InvoiceNotIssued");
        }

        if (amount.Amount <= 0 || amount > Balance)
        {
            return Error.BusinessRule("RET-5", "Errors.CustomerCredit.ExceedsBalance");
        }

        CreditedAmount += amount;
        RefreshPaymentStatus();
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
        RefreshPaymentStatus();
        return Result.Success();
    }

    /// <summary>PAY-4, PAY-6, INV-10: a payment allocation settles part of the balance. It cannot exceed what is still owed; only payment posting calls this.</summary>
    public Result ApplyPayment(Money amount)
    {
        if (!Status.IsLive())
        {
            return Error.BusinessRule("PAY-6", "Errors.Payments.InvoiceNotOpen");
        }

        if (amount.Amount <= 0 || amount > Balance)
        {
            return Error.BusinessRule("PAY-6", "Errors.Payments.ExceedsBalance");
        }

        PaidAmount += amount;
        RefreshPaymentStatus();
        return Result.Success();
    }

    /// <summary>INV-4: notes are not financial, so an Issued invoice may still change them.</summary>
    public Result UpdateNotes(string? notes)
    {
        if (Status == SalesInvoiceStatus.Cancelled)
        {
            return Error.BusinessRule("INV-4", "Errors.SalesInvoices.Immutable");
        }

        Notes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim();
        return Result.Success();
    }

    /// <summary>INV-10: keeps the stored status in step with what payment posting and credits did. Paid when nothing is owed, PartiallyPaid when some money was paid, else Issued.</summary>
    private void RefreshPaymentStatus()
    {
        if (!Status.IsLive())
        {
            return;
        }

        Status = Balance.Amount <= 0 ? SalesInvoiceStatus.Paid : PaidAmount.Amount > 0 ? SalesInvoiceStatus.PartiallyPaid : SalesInvoiceStatus.Issued;
    }

    private Result SetContent(DateOnly invoiceDate, DateOnly dueDate, Guid? warehouseId, string? notes, IReadOnlyList<SalesInvoiceLineInput> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var errors = new Dictionary<string, string[]>();

        if (dueDate < invoiceDate)
        {
            errors["DueDate"] = ["Errors.SalesInvoices.DueBeforeInvoice"]; // INV-11
        }

        if (lines.Count == 0)
        {
            errors["Lines"] = ["Errors.SalesInvoices.NoLines"];
        }

        if (errors.Count > 0)
        {
            return Error.Validation("INV-2", "Errors.Validation", errors);
        }

        var items = new List<SalesInvoiceItem>();
        var lineNo = 1;
        foreach (var line in lines)
        {
            var item = SalesInvoiceItem.Create(lineNo++, line);
            if (item.IsFailure)
            {
                return item.Error;
            }

            items.Add(item.Value);
        }

        InvoiceDate = invoiceDate;
        DueDate = dueDate;
        WarehouseId = warehouseId;
        Notes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim();
        _items.Clear();
        _items.AddRange(items);
        return Result.Success();
    }
}

/// <summary>ERD §6 (sales.InvoiceItem).</summary>
public sealed class SalesInvoiceItem : TenantEntity, IAudited
{
    private SalesInvoiceItem()
    {
        Description = string.Empty;
    }

    public Guid SalesInvoiceId { get; private set; }

    public int LineNo { get; private set; }

    /// <summary>Null for a line that is not a product (delivery, a service).</summary>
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
    public Cost UnitPrice { get; private set; }

    public Money DiscountAmount { get; private set; }

    public Guid? TaxId { get; private set; }

    /// <summary>TAX-3: why an exempt line is exempt, chosen while the invoice is a draft. Kept only when the line turns out exempt.</summary>
    public Guid? TaxExemptionReasonId { get; private set; }

    // Snapshot at Issue (INV-7).
    public TaxType? TaxType { get; private set; }

    public decimal? TaxRate { get; private set; }

    /// <summary>TAX-3, INV-7: the reason's wording at Issue, so a later edit of the reason never changes a printed invoice.</summary>
    public string? TaxExemptionReasonText { get; private set; }

    /// <summary>The Arabic wording of the same reason, when it has one; the Arabic print shows it and falls back to <see cref="TaxExemptionReasonText"/>.</summary>
    public string? TaxExemptionReasonTextAr { get; private set; }

    /// <summary>Quantity × price, before discount, as entered.</summary>
    public Money GrossAmount { get; private set; }

    /// <summary>After discount, excluding tax.</summary>
    public Money NetAmount { get; private set; }

    public Money TaxAmount { get; private set; }

    public Money LineTotal { get; private set; }

    /// <summary>What one base unit cost when it left stock (the average at that moment). Set at Issue for stocked lines; a return restocks at this cost (RET-3).</summary>
    public Cost? SaleUnitCost { get; private set; }

    /// <summary>Base units already returned by the customer (RET-2); never more than <see cref="BaseQuantity"/>.</summary>
    public Quantity ReturnedQuantity { get; private set; }

    /// <summary>RET-2: the quantity that can still come back.</summary>
    public Quantity Returnable => BaseQuantity - ReturnedQuantity;

    internal static Result<SalesInvoiceItem> Create(int lineNo, SalesInvoiceLineInput line)
    {
        ArgumentNullException.ThrowIfNull(line);
        var errors = new Dictionary<string, string[]>();
        var prefix = $"Lines[{lineNo}]";

        if (line.Quantity <= 0 || !Quantity.HasValidScale(line.Quantity))
        {
            errors[$"{prefix}.Quantity"] = ["Errors.SalesInvoices.QuantityInvalid"];
        }

        if (line.UnitPrice < 0)
        {
            errors[$"{prefix}.UnitPrice"] = ["Errors.SalesInvoices.PriceInvalid"];
        }

        if (line.DiscountAmount < 0)
        {
            errors[$"{prefix}.Discount"] = ["Errors.SalesInvoices.DiscountInvalid"];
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
            errors[$"{prefix}.Unit"] = ["Errors.SalesInvoices.UnitRequired"];
        }

        if (errors.Count > 0)
        {
            return Error.Validation("INV-2", "Errors.Validation", errors);
        }

        var quantity = Quantity.Of(line.Quantity);
        var price = Cost.Of(line.UnitPrice);
        var factor = line.ProductId is null ? 1m : line.ConversionFactor;
        var gross = price.Total(quantity);
        var discount = Money.Of(line.DiscountAmount);
        if (discount > gross)
        {
            return Error.Validation("INV-8", "Errors.Validation", new Dictionary<string, string[]> { [$"{prefix}.Discount"] = ["Errors.Tax.DiscountExceedsLine"] });
        }

        return new SalesInvoiceItem
        {
            LineNo = lineNo,
            ProductId = line.ProductId,
            Description = string.IsNullOrWhiteSpace(line.Description) ? string.Empty : line.Description.Trim(),
            WarehouseId = line.WarehouseId,
            UnitId = line.ProductId is null ? null : line.UnitId,
            ConversionFactor = factor,
            Quantity = quantity,
            BaseQuantity = quantity.ToBase(factor),
            UnitPrice = price,
            DiscountAmount = discount,
            TaxId = line.TaxId,
            TaxExemptionReasonId = line.TaxExemptionReasonId,
            GrossAmount = gross,
        };
    }

    /// <summary>The product line's description is its product name at the time (set by the handler on a product line).</summary>
    public void DescribeAs(string description) => Description = description;

    /// <summary>INV-9, RET-3: records what the goods cost when they left, so a return can bring them back at that cost.</summary>
    public void RecordSaleCost(Cost unitCost) => SaleUnitCost = unitCost;

    internal Result ReturnBase(Quantity baseQuantity)
    {
        if (!baseQuantity.IsPositive)
        {
            return Error.Validation("RET-2", "Errors.Validation", new Dictionary<string, string[]> { ["Quantity"] = ["Errors.SalesReturns.QuantityInvalid"] });
        }

        if (baseQuantity > Returnable)
        {
            return Error.BusinessRule("RET-2", "Errors.SalesReturns.ExceedsInvoiced");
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

    /// <summary>Works out this line's tax and copies the rate onto it (TAX-5, INV-7).</summary>
    internal Result<TaxedLine> Freeze(ResolvedTaxRate tax, bool pricesIncludeTax, ExemptionWording? exemptionReason)
    {
        var taxed = TaxCalculator.Calculate(GrossAmount - DiscountAmount, tax.Type, tax.Rate, pricesIncludeTax);
        if (taxed.IsFailure)
        {
            return taxed;
        }

        TaxType = tax.Type;
        TaxRate = tax.Rate;
        var exempt = tax.Type == Bmp.Domain.Platform.TaxType.Exempt;
        TaxExemptionReasonText = exempt ? exemptionReason?.Text : null;
        TaxExemptionReasonTextAr = exempt ? exemptionReason?.TextAr : null;
        if (tax.Type != Bmp.Domain.Platform.TaxType.Exempt)
        {
            TaxExemptionReasonId = null; // a reason on a line that is not exempt means nothing
        }

        NetAmount = taxed.Value.Net;
        TaxAmount = taxed.Value.Tax;
        LineTotal = taxed.Value.Total;
        return taxed;
    }
}
