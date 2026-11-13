namespace Bmp.Contracts;

// Request shapes of the rest of the v1 surface (backlog B-21). Plain data only, like ApiContracts.cs: an enum travels as its name (a string) and the
// business is never named in a request, it comes from the token (ISO-2). What an endpoint answers is the Application view of the thing, as in B-20.

/// <summary>The reason a document is voided, cancelled, rejected or refunded for. Rules that need one refuse an empty reason.</summary>
public sealed record ReasonRequest(string? Reason = null);

public sealed record NotesRequest(string? Notes = null);

public sealed record AmountRequest(decimal Amount);

// ---- Customers and suppliers ------------------------------------------------------------------------------------------

public sealed record PartyRequest(
    string Code, string Name, string? NameAr = null, string? TaxNumber = null, string? Phone = null, string? Email = null, string? AddressLine = null,
    string? City = null, string? Notes = null, int? PaymentTermDays = null);

/// <summary><see cref="CustomerType"/> is Individual or Business.</summary>
public sealed record SaveCustomerRequest(PartyRequest Party, string CustomerType = "Individual", decimal? CreditLimit = null);

public sealed record SaveSupplierRequest(PartyRequest Party, string? BankDetails = null);

// ---- Sales: invoices, returns, credit ---------------------------------------------------------------------------------

public sealed record ReviseSalesInvoiceRequest(
    DateOnly InvoiceDate, DateOnly DueDate, IReadOnlyList<SalesInvoiceLineRequest> Lines, Guid? WarehouseId = null, string? Notes = null);

public sealed record SalesReturnLineRequest(Guid SalesInvoiceItemId, decimal Quantity, bool Restock = true, Guid? LocationId = null);

public sealed record CreateSalesReturnRequest(
    Guid InvoiceId, IReadOnlyList<SalesReturnLineRequest> Lines, Guid? WarehouseId = null, DateOnly? ReturnDate = null, string? Reason = null);

public sealed record ReviseSalesReturnRequest(
    DateOnly ReturnDate, IReadOnlyList<SalesReturnLineRequest> Lines, Guid? WarehouseId = null, string? Reason = null);

public sealed record PriceAdjustmentRequest(Guid InvoiceItemId, decimal Amount, string? Reason, DateOnly? IssueDate = null);

// ---- Payments ---------------------------------------------------------------------------------------------------------

public sealed record RefundPaymentRequest(decimal Amount, Guid FinancialAccountId, string Method, string? Reason = null, DateOnly? PaymentDate = null);

public sealed record AllocatePaymentRequest(Guid InvoiceId, decimal Amount);

public sealed record ClearChequeRequest(bool Cleared, DateOnly? ClearedOn = null);

/// <summary>Start a card or wallet payment of an invoice with the gateway (for example <c>thawani</c>). The customer comes back to one of the two addresses.</summary>
public sealed record InitiateOnlinePaymentRequest(Guid InvoiceId, string GatewayCode, Uri SuccessUrl, Uri CancelUrl);

public sealed record RefundOnlinePaymentRequest(decimal Amount, string? Reason = null);

// ---- Expenses and income ----------------------------------------------------------------------------------------------

public sealed record CreateExpenseRequest(
    Guid BranchId, Guid CategoryId, Guid FinancialAccountId, decimal Amount, Guid? SupplierId = null, DateOnly? Date = null, Guid? TaxId = null, string? Description = null);

public sealed record CreateIncomeRequest(
    Guid BranchId, Guid CategoryId, Guid FinancialAccountId, decimal Amount, Guid? CustomerId = null, DateOnly? Date = null, Guid? TaxId = null, string? Description = null);

// ---- Purchasing -------------------------------------------------------------------------------------------------------

public sealed record PurchaseInvoiceLineRequest(
    Guid? ProductId, string? Description, Guid? UnitId, decimal Quantity, decimal UnitCost, decimal DiscountAmount = 0m, Guid? TaxId = null, Guid? WarehouseId = null,
    Guid? PurchaseOrderItemId = null);

public sealed record CreatePurchaseInvoiceRequest(
    Guid BranchId, Guid SupplierId, string SupplierInvoiceNumber, IReadOnlyList<PurchaseInvoiceLineRequest> Lines, DateOnly? SupplierInvoiceDate = null,
    DateOnly? InvoiceDate = null, DateOnly? DueDate = null, Guid? WarehouseId = null, Guid? PurchaseOrderId = null, string? Notes = null);

public sealed record RevisePurchaseInvoiceRequest(
    string SupplierInvoiceNumber, DateOnly SupplierInvoiceDate, DateOnly InvoiceDate, DateOnly DueDate, IReadOnlyList<PurchaseInvoiceLineRequest> Lines,
    Guid? WarehouseId = null, Guid? PurchaseOrderId = null, string? Notes = null);

public sealed record PurchaseLineRequest(Guid ProductId, Guid UnitId, decimal Quantity, decimal UnitCost);

public sealed record CreatePurchaseOrderRequest(
    Guid BranchId, Guid SupplierId, IReadOnlyList<PurchaseLineRequest> Lines, Guid? WarehouseId = null, DateOnly? OrderDate = null, DateOnly? ExpectedDate = null,
    string? Notes = null);

public sealed record RevisePurchaseOrderRequest(
    DateOnly OrderDate, IReadOnlyList<PurchaseLineRequest> Lines, Guid? WarehouseId = null, DateOnly? ExpectedDate = null, string? Notes = null);

public sealed record PurchaseReturnLineRequest(Guid PurchaseInvoiceItemId, decimal Quantity, Guid? LocationId = null);

public sealed record CreatePurchaseReturnRequest(
    Guid InvoiceId, IReadOnlyList<PurchaseReturnLineRequest> Lines, Guid? WarehouseId = null, DateOnly? ReturnDate = null, string? Reason = null);

public sealed record RevisePurchaseReturnRequest(
    DateOnly ReturnDate, IReadOnlyList<PurchaseReturnLineRequest> Lines, Guid? WarehouseId = null, string? Reason = null);

// ---- Stock ------------------------------------------------------------------------------------------------------------

public sealed record StockLineRequest(Guid ProductId, Guid UnitId, decimal Quantity, Guid? LocationId = null, decimal? UnitCost = null, string? Notes = null);

/// <summary><see cref="Reason"/> is Damage, Loss, Expiry, Found, Correction or Other.</summary>
public sealed record CreateAdjustmentRequest(Guid WarehouseId, string Reason, IReadOnlyList<StockLineRequest> Lines, string? ReasonNote = null);

public sealed record ReviseAdjustmentRequest(string Reason, IReadOnlyList<StockLineRequest> Lines, string? ReasonNote = null);

public sealed record OpeningBalanceRequest(Guid WarehouseId, IReadOnlyList<StockLineRequest> Lines);

public sealed record TransferLineRequest(Guid ProductId, Guid UnitId, decimal Quantity, Guid? SourceLocationId = null, Guid? DestinationLocationId = null);

public sealed record CreateTransferRequest(
    Guid SourceWarehouseId, Guid DestinationWarehouseId, IReadOnlyList<TransferLineRequest> Lines, DateOnly? Date = null, string? Notes = null);

public sealed record ReviseTransferRequest(DateOnly Date, IReadOnlyList<TransferLineRequest> Lines, string? Notes = null);

public sealed record CreateCountRequest(Guid WarehouseId);

public sealed record CountedLineRequest(Guid ProductId, decimal Counted, Guid? LocationId = null);

public sealed record RecordCountRequest(IReadOnlyList<CountedLineRequest> Lines);

// ---- Catalogue management (products, categories, units, status) -------------------------------------------------------

public sealed record ActiveRequest(bool Active);

/// <summary><see cref="ProductType"/> is Goods or Service. <see cref="Barcode"/>, <see cref="Price"/> and <see cref="MinPrice"/> belong to the base unit.</summary>
public sealed record SaveProductRequest(
    string Name, Guid BaseUnitId, string ProductType = "Goods", string? Sku = null, string? NameAr = null, Guid? CategoryId = null, Guid? TaxId = null,
    bool TrackInventory = true, decimal? ReorderLevel = null, string? Barcode = null, decimal? Price = null, decimal? MinPrice = null);

public sealed record AddProductUnitRequest(Guid UnitId, decimal ConversionFactor, string? Barcode = null);

public sealed record BarcodeRequest(string? Barcode);

public sealed record PriceRequest(decimal Price, decimal? MinPrice = null);

public sealed record SaveCategoryRequest(string Name, string? Code = null, string? NameAr = null, Guid? ParentId = null);

public sealed record SaveUnitRequest(string Code, string Name, bool AllowsFraction = false, string? NameAr = null);
