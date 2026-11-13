using Bmp.Application.Catalog;
using Bmp.Application.Finance;
using Bmp.Application.Inventory;
using Bmp.Application.Purchasing;
using Bmp.Application.Sales;
using Bmp.Contracts;
using Bmp.Domain.Common;
using Bmp.Domain.Core;

namespace Bmp.Api;

/// <summary>Request-to-command mapping shared by the endpoint groups (backlog B-21). Only shape changes here; every rule lives in the handlers.</summary>
internal static partial class Endpoints
{
    /// <summary>An enum sent as its name (case does not matter). Anything else, including a bare number, is a 400 that names the field.</summary>
    private static bool Parse<T>(string? text, string field, string code, out T value, out ApiOutcome? problem)
        where T : struct, Enum
    {
        if (!string.IsNullOrWhiteSpace(text) && !text.All(char.IsDigit) && Enum.TryParse(text, ignoreCase: true, out value) && Enum.IsDefined(value))
        {
            problem = null;
            return true;
        }

        value = default;
        problem = ApiOutcome.Fail(Error.Validation(code, "Errors.Validation", new Dictionary<string, string[]> { [field] = ["Errors.Validation.ValueInvalid"] }));
        return false;
    }

    /// <summary>A missing party object is empty fields, which the handler refuses as a validation problem (400), not a crash.</summary>
    private static PartyInput Party(PartyRequest? p)
    {
        p ??= new PartyRequest(string.Empty, string.Empty);
        return new(p.Code, p.Name, p.NameAr, p.TaxNumber, p.Phone, p.Email, p.AddressLine, p.City, p.Notes, p.PaymentTermDays);
    }

    private static ProductInput ProductOf(SaveProductRequest r, ProductType type) =>
        new(r.Sku, r.Name, r.NameAr, type, r.CategoryId, r.BaseUnitId, r.TaxId, r.TrackInventory, r.ReorderLevel);

    private static List<SalesInvoiceLine> SaleLines(IReadOnlyList<SalesInvoiceLineRequest>? lines) =>
        [.. (lines ?? []).Select(l => new SalesInvoiceLine(l.ProductId, l.Description, l.UnitId, l.Quantity, l.UnitPrice, l.DiscountAmount, l.TaxId, l.WarehouseId, l.TaxExemptionReasonId))];

    private static List<SalesReturnLine> SalesReturnLines(IReadOnlyList<SalesReturnLineRequest>? lines) =>
        [.. (lines ?? []).Select(l => new SalesReturnLine(l.SalesInvoiceItemId, l.Quantity, l.Restock, l.LocationId))];

    private static List<PurchaseInvoiceLine> PurchaseInvoiceLines(IReadOnlyList<PurchaseInvoiceLineRequest>? lines) =>
        [.. (lines ?? []).Select(l => new PurchaseInvoiceLine(l.ProductId, l.Description, l.UnitId, l.Quantity, l.UnitCost, l.DiscountAmount, l.TaxId, l.WarehouseId, l.PurchaseOrderItemId))];

    private static List<PurchaseLine> PurchaseLines(IReadOnlyList<PurchaseLineRequest>? lines) =>
        [.. (lines ?? []).Select(l => new PurchaseLine(l.ProductId, l.UnitId, l.Quantity, l.UnitCost))];

    private static List<PurchaseReturnLine> PurchaseReturnLines(IReadOnlyList<PurchaseReturnLineRequest>? lines) =>
        [.. (lines ?? []).Select(l => new PurchaseReturnLine(l.PurchaseInvoiceItemId, l.Quantity, l.LocationId))];

    private static List<StockLineInput> StockLines(IReadOnlyList<StockLineRequest>? lines) =>
        [.. (lines ?? []).Select(l => new StockLineInput(l.ProductId, l.LocationId, l.UnitId, l.Quantity, l.UnitCost, l.Notes))];

    private static List<TransferLine> TransferLines(IReadOnlyList<TransferLineRequest>? lines) =>
        [.. (lines ?? []).Select(l => new TransferLine(l.ProductId, l.UnitId, l.Quantity, l.SourceLocationId, l.DestinationLocationId))];

    private static List<CountedLine> CountedLines(IReadOnlyList<CountedLineRequest>? lines) =>
        [.. (lines ?? []).Select(l => new CountedLine(l.ProductId, l.LocationId, l.Counted))];
}
