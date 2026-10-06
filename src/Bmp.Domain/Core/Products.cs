using Bmp.Domain.Common;

namespace Bmp.Domain.Core;

public enum ProductType
{
    Goods,
    Service,
}

public enum CostMethod
{
    WeightedAverage,
}

/// <summary>The editable facts of a product (ERD §4.4); the units and prices are managed through the aggregate.</summary>
public sealed record ProductDetails(
    string? Sku, string Name, string? NameAr, ProductType ProductType, Guid? CategoryId, Guid? TaxId, bool TrackInventory, decimal? ReorderLevel);

/// <summary>
/// ERD §4.4 (core.Product), MST-3..6. The base unit always has a <see cref="ProductUnit"/> row with factor 1; every
/// stored quantity is in the base unit (MST-5). The "used in a document / has a movement" locks (MST-4, MST-5) are
/// enforced by the handler, which knows about the other modules.
/// </summary>
public sealed class Product : TenantEntity, IHasRowVersion, IAudited
{
    private readonly List<ProductUnit> _units = [];
    private readonly List<ProductPrice> _prices = [];

    private Product()
    {
        Name = string.Empty;
    }

    public string? Sku { get; private set; }

    public string Name { get; private set; }

    public string? NameAr { get; private set; }

    public ProductType ProductType { get; private set; }

    public Guid? CategoryId { get; private set; }

    public Guid BaseUnitId { get; private set; }

    /// <summary>The default tax for new document lines.</summary>
    public Guid? TaxId { get; private set; }

    /// <summary>MST-3: false for services and non-tracked goods, which never create stock movements.</summary>
    public bool TrackInventory { get; private set; }

    public CostMethod CostMethod { get; private set; }

    public Quantity? ReorderLevel { get; private set; }

    public RecordStatus Status { get; private set; }

    public IReadOnlyCollection<ProductUnit> Units => _units;

    public IReadOnlyCollection<ProductPrice> Prices => _prices;

    public byte[] RowVersion { get; private set; } = [];

    public bool IsActive => Status == RecordStatus.Active;

    public static Result<Product> Create(ProductDetails details, Guid baseUnitId, string? baseBarcode)
    {
        ArgumentNullException.ThrowIfNull(details);
        if (baseUnitId == Guid.Empty)
        {
            return Error.Validation("MST-5", "Errors.Validation", Field("BaseUnitId", "Errors.Required"));
        }

        var product = new Product { BaseUnitId = baseUnitId, CostMethod = CostMethod.WeightedAverage, Status = RecordStatus.Active };
        var applied = product.Apply(details);
        if (applied.IsFailure)
        {
            return applied.Error;
        }

        product._units.Add(new ProductUnit(product.Id, baseUnitId, 1m, Clean(baseBarcode)));
        return product;
    }

    public Result Update(ProductDetails details) => Apply(details);

    /// <summary>MST-5: only while the product has no other units or prices, whose factors and amounts are relative to the base unit.</summary>
    public Result ChangeBaseUnit(Guid newBaseUnitId)
    {
        if (newBaseUnitId == BaseUnitId)
        {
            return Result.Success();
        }

        if (_units.Count > 1 || _prices.Count > 0)
        {
            return Error.BusinessRule("MST-5", "Errors.Products.BaseUnitHasUnitsOrPrices");
        }

        var barcode = _units.Single().Barcode;
        _units.Clear();
        BaseUnitId = newBaseUnitId;
        _units.Add(new ProductUnit(Id, newBaseUnitId, 1m, barcode));
        return Result.Success();
    }

    public Result AddUnit(Guid unitId, decimal factor, string? barcode)
    {
        if (_units.Any(u => u.UnitId == unitId))
        {
            return Error.Conflict("MST-5", "Errors.Products.UnitAlreadyAdded");
        }

        if (factor <= 0 || Rounding.AwayFromZero(factor, 6) != factor)
        {
            return Error.Validation("MST-5", "Errors.Validation", Field("ConversionFactor", "Errors.Products.FactorInvalid"));
        }

        _units.Add(new ProductUnit(Id, unitId, factor, Clean(barcode)));
        return Result.Success();
    }

    public Result RemoveUnit(Guid unitId)
    {
        if (unitId == BaseUnitId)
        {
            return Error.BusinessRule("MST-5", "Errors.Products.BaseUnitCannotBeRemoved");
        }

        var unit = _units.SingleOrDefault(u => u.UnitId == unitId);
        if (unit is null)
        {
            return Error.NotFound("MST-5", "Errors.Products.UnitNotFound");
        }

        _units.Remove(unit);
        _prices.RemoveAll(p => p.UnitId == unitId);
        return Result.Success();
    }

    public Result SetBarcode(Guid unitId, string? barcode)
    {
        var unit = _units.SingleOrDefault(u => u.UnitId == unitId);
        if (unit is null)
        {
            return Error.NotFound("MST-5", "Errors.Products.UnitNotFound");
        }

        unit.SetBarcode(Clean(barcode));
        return Result.Success();
    }

    /// <summary>MST-6: a price change affects new documents only; issued documents keep their snapshots.</summary>
    public Result SetPrice(Guid unitId, Money price, Money? minPrice)
    {
        if (_units.All(u => u.UnitId != unitId))
        {
            return Error.NotFound("MST-5", "Errors.Products.UnitNotFound");
        }

        if (price.IsNegative || minPrice is { IsNegative: true } || (minPrice is { } min && min > price))
        {
            return Error.Validation("MST-6", "Errors.Validation", Field("Price", "Errors.Products.PriceInvalid"));
        }

        var existing = _prices.SingleOrDefault(p => p.UnitId == unitId);
        if (existing is null)
        {
            _prices.Add(new ProductPrice(Id, unitId, price, minPrice));
        }
        else
        {
            existing.Change(price, minPrice);
        }

        return Result.Success();
    }

    public void Deactivate() => Status = RecordStatus.Inactive;

    public void Activate() => Status = RecordStatus.Active;

    public static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private Result Apply(ProductDetails details)
    {
        if (string.IsNullOrWhiteSpace(details.Name))
        {
            return Error.Validation("MST-1", "Errors.Validation", Field("Name", "Errors.Required"));
        }

        if (details.ProductType == ProductType.Service && details.TrackInventory)
        {
            return Error.BusinessRule("MST-3", "Errors.Products.ServiceCannotTrackInventory");
        }

        Quantity? reorder = null;
        if (details.ReorderLevel is { } level)
        {
            if (level < 0 || !Quantity.HasValidScale(level))
            {
                return Error.Validation("MST-3", "Errors.Validation", Field("ReorderLevel", "Errors.Products.ReorderLevelInvalid"));
            }

            reorder = Quantity.Of(level);
        }

        Sku = Clean(details.Sku);
        Name = details.Name.Trim();
        NameAr = Clean(details.NameAr);
        ProductType = details.ProductType;
        CategoryId = details.CategoryId;
        TaxId = details.TaxId;
        TrackInventory = details.TrackInventory;
        ReorderLevel = reorder;
        return Result.Success();
    }

    private static Dictionary<string, string[]> Field(string name, string message) => new() { [name] = [message] };
}

/// <summary>ERD §4.4 (core.ProductUnit): a unit the product can be sold or bought in, with its factor to the base unit.</summary>
public sealed class ProductUnit : TenantEntity, IAudited
{
    private ProductUnit()
    {
    }

    internal ProductUnit(Guid productId, Guid unitId, decimal conversionFactor, string? barcode)
    {
        ProductId = productId;
        UnitId = unitId;
        ConversionFactor = conversionFactor;
        Barcode = barcode;
    }

    public Guid ProductId { get; private set; }

    public Guid UnitId { get; private set; }

    /// <summary>Base units per one of this unit (the base unit itself is 1).</summary>
    public decimal ConversionFactor { get; private set; }

    public string? Barcode { get; private set; }

    internal void SetBarcode(string? barcode) => Barcode = barcode;
}

/// <summary>ERD §4.4 (core.ProductPrice): the selling price per unit. Price lists are a later version.</summary>
public sealed class ProductPrice : TenantEntity, IAudited
{
    private ProductPrice()
    {
    }

    internal ProductPrice(Guid productId, Guid unitId, Money price, Money? minPrice)
    {
        ProductId = productId;
        UnitId = unitId;
        Price = price;
        MinPrice = minPrice;
    }

    public Guid ProductId { get; private set; }

    public Guid UnitId { get; private set; }

    public Money Price { get; private set; }

    public Money? MinPrice { get; private set; }

    internal void Change(Money price, Money? minPrice)
    {
        Price = price;
        MinPrice = minPrice;
    }
}
