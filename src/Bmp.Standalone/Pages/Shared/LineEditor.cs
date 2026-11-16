using Bmp.Application.Catalog;

namespace Bmp.Web.Pages.Shared;

/// <summary>One row of a document form. <see cref="Option"/> is <c>productId|unitId</c>, so a row names both the product and the unit it is counted in.</summary>
public sealed class LineForm
{
    public string? Option { get; set; }

    public decimal? Quantity { get; set; }

    public decimal? Cost { get; set; }

    public string? Notes { get; set; }

    public bool IsBlank => string.IsNullOrWhiteSpace(Option) && Quantity is null && Cost is null;

    public bool TryParse(out Guid productId, out Guid unitId)
    {
        productId = unitId = Guid.Empty;
        var parts = Option?.Split('|');
        return parts is { Length: 2 } && Guid.TryParse(parts[0], out productId) && Guid.TryParse(parts[1], out unitId);
    }

    public static string Join(Guid productId, Guid unitId) => $"{productId}|{unitId}";
}

public sealed record LineOption(string Value, string Label);

/// <summary>What the line partial needs: the choices, the rows to show, and which columns.</summary>
public sealed record LineRows(IReadOnlyList<LineOption> Options, IReadOnlyList<LineForm> Rows, string QuantityLabel, bool ShowCost, string CostLabel = "Unit cost", string Prefix = "Lines");

public static class LineOptions
{
    /// <summary>One choice per product and unit, so no script is needed to pick a unit for a product.</summary>
    public static IReadOnlyList<LineOption> From(IEnumerable<ProductView> products, bool trackedOnly) =>
    [
        .. products
            .Where(p => p.Status == Bmp.Domain.Core.RecordStatus.Active && (!trackedOnly || p.TrackInventory))
            .SelectMany(p => p.Units.Select(u => new LineOption(
                LineForm.Join(p.Id, u.UnitId),
                u.IsBase ? $"{p.Name} ({u.UnitCode})" : $"{p.Name} ({u.UnitCode}, {u.ConversionFactor:0.######} {p.BaseUnitCode})"))),
    ];

    /// <summary>The rows the user filled in, plus empty ones up to <paramref name="total"/> so more can be added without script.</summary>
    public static List<LineForm> Pad(IEnumerable<LineForm>? rows, int total)
    {
        var list = rows?.Where(r => !r.IsBlank).ToList() ?? [];
        while (list.Count < total)
        {
            list.Add(new LineForm());
        }

        return list;
    }
}

/// <summary>Turns the filled-in rows of a form into command lines. An incomplete row is an error, not silently dropped.</summary>
public static class LineMapping
{
    public static Bmp.Domain.Common.Result<IReadOnlyList<T>> Map<T>(IEnumerable<LineForm>? rows, Func<Guid, Guid, LineForm, T> build, bool costRequired = false)
    {
        var lines = new List<T>();
        var n = 0;
        foreach (var row in (rows ?? []).Where(r => !r.IsBlank))
        {
            n++;
            if (!row.TryParse(out var product, out var unit) || row.Quantity is null || (costRequired && row.Cost is null))
            {
                return Bmp.Domain.Common.Error.Validation(
                    "UI-1", "Errors.Validation", new Dictionary<string, string[]> { [$"Line {n}"] = ["Choose a product and enter the quantity" + (costRequired ? " and cost." : ".")] });
            }

            lines.Add(build(product, unit, row));
        }

        return lines.Count == 0
            ? Bmp.Domain.Common.Error.Validation("UI-1", "Errors.Validation", new Dictionary<string, string[]> { ["Lines"] = ["Add at least one line."] })
            : Bmp.Domain.Common.Result.Success<IReadOnlyList<T>>(lines);
    }

    public static Bmp.Domain.Common.Result<IReadOnlyList<Bmp.Application.Inventory.StockLineInput>> ToStockLines(IEnumerable<LineForm>? rows) =>
        Map(rows, (p, u, r) => new Bmp.Application.Inventory.StockLineInput(p, null, u, r.Quantity!.Value, r.Cost, r.Notes));

    public static Bmp.Domain.Common.Result<IReadOnlyList<Bmp.Application.Inventory.TransferLine>> ToTransferLines(IEnumerable<LineForm>? rows) =>
        Map(rows, (p, u, r) => new Bmp.Application.Inventory.TransferLine(p, u, r.Quantity!.Value, null, null));

    public static Bmp.Domain.Common.Result<IReadOnlyList<Bmp.Application.Purchasing.PurchaseLine>> ToPurchaseLines(IEnumerable<LineForm>? rows) =>
        Map(rows, (p, u, r) => new Bmp.Application.Purchasing.PurchaseLine(p, u, r.Quantity!.Value, r.Cost!.Value), costRequired: true);
}

/// <summary>One row of a purchase invoice form: a product (with its unit) or a free-text line, with discount, tax and an optional order line.</summary>
public sealed class InvoiceLineForm
{
    public string? Option { get; set; }

    public string? Description { get; set; }

    public decimal? Quantity { get; set; }

    public decimal? Cost { get; set; }

    public decimal? Discount { get; set; }

    public Guid? TaxId { get; set; }

    public Guid? OrderItemId { get; set; }

    public bool IsBlank => string.IsNullOrWhiteSpace(Option) && string.IsNullOrWhiteSpace(Description) && Quantity is null && Cost is null;

    public static List<InvoiceLineForm> Pad(IEnumerable<InvoiceLineForm>? rows, int total)
    {
        var list = rows?.Where(r => !r.IsBlank).ToList() ?? [];
        while (list.Count < total)
        {
            list.Add(new InvoiceLineForm());
        }

        return list;
    }

    public static Bmp.Domain.Common.Result<IReadOnlyList<Bmp.Application.Purchasing.PurchaseInvoiceLine>> ToLines(IEnumerable<InvoiceLineForm>? rows)
    {
        var lines = new List<Bmp.Application.Purchasing.PurchaseInvoiceLine>();
        var n = 0;
        foreach (var row in (rows ?? []).Where(r => !r.IsBlank))
        {
            n++;
            var product = new LineForm { Option = row.Option };
            var hasProduct = product.TryParse(out var productId, out var unitId);
            if ((!hasProduct && string.IsNullOrWhiteSpace(row.Description)) || row.Quantity is null || row.Cost is null)
            {
                return Bmp.Domain.Common.Error.Validation(
                    "UI-1", "Errors.Validation", new Dictionary<string, string[]> { [$"Line {n}"] = ["Choose a product (or type a description) and enter the quantity and cost."] });
            }

            lines.Add(new Bmp.Application.Purchasing.PurchaseInvoiceLine(
                hasProduct ? productId : null, row.Description, hasProduct ? unitId : null, row.Quantity.Value, row.Cost.Value, row.Discount ?? 0m, row.TaxId, null, row.OrderItemId));
        }

        return lines.Count == 0
            ? Bmp.Domain.Common.Error.Validation("UI-1", "Errors.Validation", new Dictionary<string, string[]> { ["Lines"] = ["Add at least one line."] })
            : Bmp.Domain.Common.Result.Success<IReadOnlyList<Bmp.Application.Purchasing.PurchaseInvoiceLine>>(lines);
    }
}

public sealed record TaxOption(Guid Id, string Label);

/// <summary>What the invoice line partial needs.</summary>
public sealed record InvoiceRows(IReadOnlyList<LineOption> Options, IReadOnlyList<TaxOption> Taxes, IReadOnlyList<InvoiceLineForm> Rows);

/// <summary>One row of a sales invoice form. A blank price means "use the product's list price".</summary>
public sealed class SaleLineForm
{
    public string? Option { get; set; }

    public string? Description { get; set; }

    public decimal? Quantity { get; set; }

    public decimal? Price { get; set; }

    public decimal? Discount { get; set; }

    public Guid? TaxId { get; set; }

    /// <summary>TAX-3: the reason a line is exempt. Needed only when the line's tax turns out to be exempt.</summary>
    public Guid? ExemptionReasonId { get; set; }

    public bool IsBlank => string.IsNullOrWhiteSpace(Option) && string.IsNullOrWhiteSpace(Description) && Quantity is null && Price is null;

    public static List<SaleLineForm> Pad(IEnumerable<SaleLineForm>? rows, int total)
    {
        var list = rows?.Where(r => !r.IsBlank).ToList() ?? [];
        while (list.Count < total)
        {
            list.Add(new SaleLineForm());
        }

        return list;
    }

    public static Bmp.Domain.Common.Result<IReadOnlyList<Bmp.Application.Sales.SalesInvoiceLine>> ToLines(IEnumerable<SaleLineForm>? rows)
    {
        var lines = new List<Bmp.Application.Sales.SalesInvoiceLine>();
        var n = 0;
        foreach (var row in (rows ?? []).Where(r => !r.IsBlank))
        {
            n++;
            var product = new LineForm { Option = row.Option };
            var hasProduct = product.TryParse(out var productId, out var unitId);
            if ((!hasProduct && string.IsNullOrWhiteSpace(row.Description)) || row.Quantity is null || (!hasProduct && row.Price is null))
            {
                return Bmp.Domain.Common.Error.Validation(
                    "UI-1", "Errors.Validation", new Dictionary<string, string[]> { [$"Line {n}"] = ["Choose a product (or type a description and price) and enter the quantity."] });
            }

            lines.Add(new Bmp.Application.Sales.SalesInvoiceLine(
                hasProduct ? productId : null, row.Description, hasProduct ? unitId : null, row.Quantity.Value, row.Price, row.Discount ?? 0m, row.TaxId, null, row.ExemptionReasonId));
        }

        return lines.Count == 0
            ? Bmp.Domain.Common.Error.Validation("UI-1", "Errors.Validation", new Dictionary<string, string[]> { ["Lines"] = ["Add at least one line."] })
            : Bmp.Domain.Common.Result.Success<IReadOnlyList<Bmp.Application.Sales.SalesInvoiceLine>>(lines);
    }
}

/// <summary>What the sales line partial needs.</summary>
public sealed record SaleRows(IReadOnlyList<LineOption> Options, IReadOnlyList<TaxOption> Taxes, IReadOnlyList<SaleLineForm> Rows, IReadOnlyList<TaxOption>? Reasons = null);
