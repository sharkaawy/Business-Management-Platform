using Bmp.Application.Abstractions;
using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Authorization;
using Bmp.Application.Branches;
using Bmp.Application.Limits;
using Bmp.Application.Querying;
using Bmp.Domain.Common;
using Bmp.Domain.Core;
using Microsoft.EntityFrameworkCore;

namespace Bmp.Application.Catalog;

public sealed record ProductInput(
    string? Sku, string Name, string? NameAr, ProductType ProductType, Guid? CategoryId, Guid BaseUnitId, Guid? TaxId,
    bool TrackInventory, decimal? ReorderLevel)
{
    internal ProductDetails Details => new(Sku, Name, NameAr, ProductType, CategoryId, TaxId, TrackInventory, ReorderLevel);
}

public sealed record ListProductsQuery(string? Search = null, Guid? CategoryId = null, RecordStatus? Status = null, PageRequest? Page = null) : IQuery<Result<IReadOnlyList<ProductView>>>;

public sealed record GetProductQuery(Guid Id) : IQuery<Result<ProductView>>;

public sealed record ProductView(
    Guid Id, string? Sku, string Name, string? NameAr, ProductType ProductType, Guid? CategoryId, string? CategoryName,
    Guid BaseUnitId, string BaseUnitCode, Guid? TaxId, bool TrackInventory, decimal? ReorderLevel, RecordStatus Status,
    IReadOnlyList<ProductUnitView> Units);

public sealed record ProductUnitView(Guid UnitId, string UnitCode, decimal ConversionFactor, string? Barcode, bool IsBase, decimal? Price, decimal? MinPrice);

/// <summary>A price needs <c>Products.ManagePrices</c> as well as <c>Products.Manage</c>.</summary>
public sealed record CreateProductCommand(ProductInput Product, string? Barcode, decimal? Price, decimal? MinPrice) : ICommand<Result<Guid>>;

/// <summary>MST-4 / MST-5: the base unit and inventory tracking cannot change once the product is in use.</summary>
public sealed record UpdateProductCommand(Guid Id, ProductInput Product) : ICommand<Result>;

public sealed record SetProductStatusCommand(Guid Id, bool Active) : ICommand<Result>;

public sealed record AddProductUnitCommand(Guid ProductId, Guid UnitId, decimal ConversionFactor, string? Barcode) : ICommand<Result>;

public sealed record RemoveProductUnitCommand(Guid ProductId, Guid UnitId) : ICommand<Result>;

public sealed record SetProductBarcodeCommand(Guid ProductId, Guid UnitId, string? Barcode) : ICommand<Result>;

public sealed record SetProductPriceCommand(Guid ProductId, Guid UnitId, decimal Price, decimal? MinPrice) : ICommand<Result>;

/// <summary>
/// What other modules say about a product's use. MST-4 locks <c>TrackInventory</c> once a stock movement exists and
/// MST-5 locks the base unit once any document uses the product. Inventory and the document modules each register one.
/// </summary>
public interface IProductUsageRule
{
    Task<bool> HasStockMovementsAsync(Guid productId, CancellationToken cancellationToken);

    Task<bool> IsUsedInDocumentsAsync(Guid productId, CancellationToken cancellationToken);
}

/// <summary>MAX_PRODUCTS counts active products (PLN-8).</summary>
internal sealed class ProductLimitCounter(IAppDbContext db) : ILimitCounter
{
    public string LimitKey => LimitKeys.MaxProducts;

    public Task<long> CountAsync(CancellationToken cancellationToken) =>
        db.Set<Product>().LongCountAsync(p => p.Status == RecordStatus.Active, cancellationToken);
}

internal static class ProductRules
{
    public static async Task<Error?> CheckReferencesAsync(IAppDbContext db, ProductInput input, bool checkBaseUnit, CancellationToken cancellationToken)
    {
        if (checkBaseUnit && !await db.Set<Unit>().AnyAsync(u => u.Id == input.BaseUnitId && u.Status == RecordStatus.Active, cancellationToken))
        {
            return Error.NotFound("MST-5", "Errors.Units.NotFound");
        }

        if (input.CategoryId is { } categoryId && !await db.Set<Category>().AnyAsync(c => c.Id == categoryId && c.Status == RecordStatus.Active, cancellationToken))
        {
            return Error.NotFound("MST-7", "Errors.Categories.NotFound");
        }

        if (input.TaxId is { } taxId && !await db.Set<Tax>().AnyAsync(t => t.Id == taxId && t.Status == RecordStatus.Active, cancellationToken))
        {
            return Error.NotFound("TAX-1", "Errors.Taxes.NotFound");
        }

        return null;
    }

    /// <summary>MST-1: SKU and barcode are unique per Activity. <paramref name="exceptProductId"/> skips the product being edited.</summary>
    public static async Task<Error?> CheckUniqueAsync(IAppDbContext db, string? sku, string? barcode, Guid? exceptProductId, CancellationToken cancellationToken)
    {
        var cleanSku = Product.Clean(sku);
        if (cleanSku is not null && await db.Set<Product>().AnyAsync(p => p.Sku == cleanSku && p.Id != exceptProductId, cancellationToken))
        {
            return Error.Conflict("MST-1", "Errors.Products.SkuTaken");
        }

        var cleanBarcode = Product.Clean(barcode);
        if (cleanBarcode is not null && await db.Set<ProductUnit>().AnyAsync(u => u.Barcode == cleanBarcode, cancellationToken))
        {
            return Error.Conflict("MST-1", "Errors.Products.BarcodeTaken");
        }

        return null;
    }

    public static async Task<Result<ProductView>> ViewAsync(IAppDbContext db, Guid id, CancellationToken cancellationToken)
    {
        var views = await ViewsAsync(db, p => p.Id == id, cancellationToken);
        return views.Count == 0 ? Error.NotFound("MST-3", "Errors.Products.NotFound") : views[0];
    }

    public static async Task<IReadOnlyList<ProductView>> ViewsAsync(
        IAppDbContext db, System.Linq.Expressions.Expression<Func<Product, bool>> filter, CancellationToken cancellationToken, PageRequest? page = null)
    {
        var products = await db.Set<Product>().AsNoTracking().Include(p => p.Units).Include(p => p.Prices).Where(filter).OrderBy(p => p.Name).ThenBy(p => p.Id)
            .SliceAsync(page, cancellationToken);
        var units = await db.Set<Unit>().AsNoTracking().ToDictionaryAsync(u => u.Id, u => u.Code, cancellationToken);
        var categories = await db.Set<Category>().AsNoTracking().ToDictionaryAsync(c => c.Id, c => c.Name, cancellationToken);

        return products.Map(p => new ProductView(
            p.Id, p.Sku, p.Name, p.NameAr, p.ProductType, p.CategoryId, p.CategoryId is { } c ? categories.GetValueOrDefault(c) : null,
            p.BaseUnitId, units.GetValueOrDefault(p.BaseUnitId, string.Empty), p.TaxId, p.TrackInventory, p.ReorderLevel?.Value, p.Status,
            [.. p.Units.OrderByDescending(u => u.UnitId == p.BaseUnitId).ThenBy(u => u.ConversionFactor).Select(u =>
            {
                var price = p.Prices.SingleOrDefault(x => x.UnitId == u.UnitId);
                return new ProductUnitView(
                    u.UnitId, units.GetValueOrDefault(u.UnitId, string.Empty), u.ConversionFactor, u.Barcode, u.UnitId == p.BaseUnitId,
                    price?.Price.Amount, price?.MinPrice?.Amount);
            })]));
    }

    public static async Task<bool> HasPermissionAsync(IPermissionService permissions, string permission, CancellationToken cancellationToken) =>
        (await permissions.GetAccessAsync(cancellationToken))?.Has(permission) == true;
}

[RequiresPermission(Permissions.Products.View)]
[RequiresModule(ModuleCodes.Products)]
public sealed class ListProductsHandler(IAppDbContext db) : IHandler<ListProductsQuery, Result<IReadOnlyList<ProductView>>>
{
    public async Task<Result<IReadOnlyList<ProductView>>> HandleAsync(ListProductsQuery request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var term = string.IsNullOrWhiteSpace(request.Search) ? null : request.Search.Trim();
        var category = request.CategoryId;
        var status = request.Status;
        var views = await ProductRules.ViewsAsync(
            db,
            p => (term == null || p.Name.Contains(term) || (p.Sku != null && p.Sku.Contains(term)) || p.Units.Any(u => u.Barcode == term))
                && (category == null || p.CategoryId == category)
                && (status == null || p.Status == status),
            cancellationToken,
            request.Page);
        return Result.Success(views);
    }
}

[RequiresPermission(Permissions.Products.View)]
[RequiresModule(ModuleCodes.Products)]
public sealed class GetProductHandler(IAppDbContext db) : IHandler<GetProductQuery, Result<ProductView>>
{
    public Task<Result<ProductView>> HandleAsync(GetProductQuery request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return ProductRules.ViewAsync(db, request.Id, cancellationToken);
    }
}

[RequiresPermission(Permissions.Products.Manage)]
[RequiresModule(ModuleCodes.Products)]
public sealed class CreateProductHandler(IAppDbContext db, ILimitGuard limits, IPermissionService permissions, IAuditWriter audit)
    : IHandler<CreateProductCommand, Result<Guid>>
{
    public async Task<Result<Guid>> HandleAsync(CreateProductCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var priced = request.Price is not null || request.MinPrice is not null;
        if (priced && !await ProductRules.HasPermissionAsync(permissions, Permissions.Products.ManagePrices, cancellationToken))
        {
            return Error.Forbidden("MST-6", "Errors.Products.PricePermission");
        }

        var error = await ProductRules.CheckReferencesAsync(db, request.Product, checkBaseUnit: true, cancellationToken)
            ?? await ProductRules.CheckUniqueAsync(db, request.Product.Sku, request.Barcode, null, cancellationToken);
        if (error is not null)
        {
            return error;
        }

        var room = await limits.EnsureCanAddAsync(LimitKeys.MaxProducts, 1, cancellationToken);
        if (room.IsFailure)
        {
            return room.Error;
        }

        var created = Product.Create(request.Product.Details, request.Product.BaseUnitId, request.Barcode);
        if (created.IsFailure)
        {
            return created.Error;
        }

        var product = created.Value;
        if (priced)
        {
            var set = product.SetPrice(request.Product.BaseUnitId, Money.Of(request.Price ?? 0m), request.MinPrice is { } min ? Money.Of(min) : null);
            if (set.IsFailure)
            {
                return set.Error;
            }
        }

        db.Set<Product>().Add(product);
        audit.Record("Product.Created", nameof(Product), product.Id.ToString(), newValues: new { product.Sku, product.Name, product.ProductType, product.TrackInventory });
        await db.SaveChangesAsync(cancellationToken);
        return product.Id;
    }
}

[RequiresPermission(Permissions.Products.Manage)]
[RequiresModule(ModuleCodes.Products)]
public sealed class UpdateProductHandler(IAppDbContext db, IEnumerable<IProductUsageRule> usage, IAuditWriter audit) : IHandler<UpdateProductCommand, Result>
{
    public async Task<Result> HandleAsync(UpdateProductCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var product = await db.Set<Product>().Include(p => p.Units).Include(p => p.Prices).SingleOrDefaultAsync(p => p.Id == request.Id, cancellationToken);
        if (product is null)
        {
            return Error.NotFound("MST-3", "Errors.Products.NotFound");
        }

        var input = request.Product;
        var baseUnitChanged = input.BaseUnitId != product.BaseUnitId;
        var error = await ProductRules.CheckReferencesAsync(db, input, baseUnitChanged, cancellationToken)
            ?? await ProductRules.CheckUniqueAsync(db, input.Sku, null, product.Id, cancellationToken);
        if (error is not null)
        {
            return error;
        }

        if (input.TrackInventory != product.TrackInventory && await AnyAsync(r => r.HasStockMovementsAsync(product.Id, cancellationToken)))
        {
            return Error.BusinessRule("MST-4", "Errors.Products.TrackInventoryLocked");
        }

        if (baseUnitChanged && await AnyAsync(r => r.IsUsedInDocumentsAsync(product.Id, cancellationToken)))
        {
            return Error.BusinessRule("MST-5", "Errors.Products.BaseUnitLocked");
        }

        var updated = product.Update(input.Details);
        if (updated.IsFailure)
        {
            return updated;
        }

        var changed = product.ChangeBaseUnit(input.BaseUnitId);
        if (changed.IsFailure)
        {
            return changed;
        }

        audit.Record("Product.Updated", nameof(Product), product.Id.ToString(), newValues: new { product.Sku, product.Name, product.TrackInventory, product.BaseUnitId });
        await db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }

    private async Task<bool> AnyAsync(Func<IProductUsageRule, Task<bool>> ask)
    {
        foreach (var rule in usage)
        {
            if (await ask(rule))
            {
                return true;
            }
        }

        return false;
    }
}

[RequiresPermission(Permissions.Products.Manage)]
[RequiresModule(ModuleCodes.Products)]
public sealed class SetProductStatusHandler(IAppDbContext db, ILimitGuard limits, IAuditWriter audit) : IHandler<SetProductStatusCommand, Result>
{
    public async Task<Result> HandleAsync(SetProductStatusCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var product = await db.Set<Product>().SingleOrDefaultAsync(p => p.Id == request.Id, cancellationToken);
        if (product is null)
        {
            return Error.NotFound("MST-3", "Errors.Products.NotFound");
        }

        if (request.Active)
        {
            if (!product.IsActive)
            {
                var room = await limits.EnsureCanAddAsync(LimitKeys.MaxProducts, 1, cancellationToken);
                if (room.IsFailure)
                {
                    return room;
                }
            }

            product.Activate();
        }
        else
        {
            product.Deactivate();
        }

        audit.Record(request.Active ? "Product.Activated" : "Product.Deactivated", nameof(Product), product.Id.ToString());
        await db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}

[RequiresPermission(Permissions.Products.Manage)]
[RequiresModule(ModuleCodes.Products)]
public sealed class AddProductUnitHandler(IAppDbContext db, IAuditWriter audit) : IHandler<AddProductUnitCommand, Result>
{
    public async Task<Result> HandleAsync(AddProductUnitCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var product = await db.Set<Product>().Include(p => p.Units).Include(p => p.Prices).SingleOrDefaultAsync(p => p.Id == request.ProductId, cancellationToken);
        if (product is null)
        {
            return Error.NotFound("MST-3", "Errors.Products.NotFound");
        }

        if (!await db.Set<Unit>().AnyAsync(u => u.Id == request.UnitId && u.Status == RecordStatus.Active, cancellationToken))
        {
            return Error.NotFound("MST-5", "Errors.Units.NotFound");
        }

        if (await ProductRules.CheckUniqueAsync(db, null, request.Barcode, product.Id, cancellationToken) is { } taken)
        {
            return taken;
        }

        var added = product.AddUnit(request.UnitId, request.ConversionFactor, request.Barcode);
        if (added.IsFailure)
        {
            return added;
        }

        audit.Record("Product.UnitAdded", nameof(Product), product.Id.ToString(), newValues: new { request.UnitId, request.ConversionFactor });
        await db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}

[RequiresPermission(Permissions.Products.Manage)]
[RequiresModule(ModuleCodes.Products)]
public sealed class RemoveProductUnitHandler(IAppDbContext db, IEnumerable<IProductUsageRule> usage, IAuditWriter audit) : IHandler<RemoveProductUnitCommand, Result>
{
    public async Task<Result> HandleAsync(RemoveProductUnitCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var product = await db.Set<Product>().Include(p => p.Units).Include(p => p.Prices).SingleOrDefaultAsync(p => p.Id == request.ProductId, cancellationToken);
        if (product is null)
        {
            return Error.NotFound("MST-3", "Errors.Products.NotFound");
        }

        // A unit that documents already used stays, so their snapshots keep a unit to point at.
        foreach (var rule in usage)
        {
            if (await rule.IsUsedInDocumentsAsync(product.Id, cancellationToken))
            {
                return Error.BusinessRule("MST-5", "Errors.Products.UnitLocked");
            }
        }

        var removed = product.RemoveUnit(request.UnitId);
        if (removed.IsFailure)
        {
            return removed;
        }

        audit.Record("Product.UnitRemoved", nameof(Product), product.Id.ToString(), newValues: new { request.UnitId });
        await db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}

[RequiresPermission(Permissions.Products.Manage)]
[RequiresModule(ModuleCodes.Products)]
public sealed class SetProductBarcodeHandler(IAppDbContext db, IAuditWriter audit) : IHandler<SetProductBarcodeCommand, Result>
{
    public async Task<Result> HandleAsync(SetProductBarcodeCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var product = await db.Set<Product>().Include(p => p.Units).SingleOrDefaultAsync(p => p.Id == request.ProductId, cancellationToken);
        if (product is null)
        {
            return Error.NotFound("MST-3", "Errors.Products.NotFound");
        }

        var clean = Product.Clean(request.Barcode);
        if (clean is not null && await db.Set<ProductUnit>().AnyAsync(
                u => u.Barcode == clean && !(u.ProductId == product.Id && u.UnitId == request.UnitId), cancellationToken))
        {
            return Error.Conflict("MST-1", "Errors.Products.BarcodeTaken");
        }

        var set = product.SetBarcode(request.UnitId, clean);
        if (set.IsFailure)
        {
            return set;
        }

        audit.Record("Product.BarcodeChanged", nameof(Product), product.Id.ToString(), newValues: new { request.UnitId, Barcode = clean });
        await db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}

/// <summary>MST-6: only new documents see the new price.</summary>
[RequiresPermission(Permissions.Products.ManagePrices)]
[RequiresModule(ModuleCodes.Products)]
public sealed class SetProductPriceHandler(IAppDbContext db, IAuditWriter audit) : IHandler<SetProductPriceCommand, Result>
{
    public async Task<Result> HandleAsync(SetProductPriceCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var product = await db.Set<Product>().Include(p => p.Units).Include(p => p.Prices).SingleOrDefaultAsync(p => p.Id == request.ProductId, cancellationToken);
        if (product is null)
        {
            return Error.NotFound("MST-3", "Errors.Products.NotFound");
        }

        var before = product.Prices.SingleOrDefault(p => p.UnitId == request.UnitId);
        var set = product.SetPrice(request.UnitId, Money.Of(request.Price), request.MinPrice is { } min ? Money.Of(min) : null);
        if (set.IsFailure)
        {
            return set;
        }

        audit.Record("Product.PriceChanged", nameof(Product), product.Id.ToString(),
            new { request.UnitId, Price = before?.Price.Amount }, new { request.UnitId, request.Price, request.MinPrice });
        await db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}
