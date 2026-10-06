using Bmp.Application.Abstractions;
using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Authorization;
using Bmp.Application.Catalog;
using Bmp.Domain.Common;
using Bmp.Domain.Core;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Bmp.Web.Pages.Products;

public sealed class IndexModel(
    IPermissionService permissions,
    IHandler<ListProductsQuery, Result<IReadOnlyList<ProductView>>> list,
    IHandler<ListUnitsQuery, Result<IReadOnlyList<UnitView>>> listUnits,
    IHandler<ListCategoriesQuery, Result<IReadOnlyList<CategoryView>>> listCategories,
    IHandler<ListTaxesQuery, Result<IReadOnlyList<TaxView>>> listTaxes,
    IHandler<CreateProductCommand, Result<Guid>> create,
    IHandler<SetProductStatusCommand, Result> setStatus,
    IHandler<AddProductUnitCommand, Result> addUnit,
    IHandler<SetProductPriceCommand, Result> setPrice) : PageModel
{
    public IReadOnlyList<ProductView> Products { get; private set; } = [];

    public IReadOnlyList<UnitView> Units { get; private set; } = [];

    public IReadOnlyList<CategoryView> Categories { get; private set; } = [];

    public IReadOnlyList<TaxView> Taxes { get; private set; } = [];

    public bool CanManage { get; private set; }

    public bool CanManagePrices { get; private set; }

    public string? Search { get; private set; }

    public string? Message { get; private set; }

    public bool Failed { get; private set; }

    public List<string> Details { get; } = [];

    public Task OnGetAsync(string? search) => LoadAsync(search);

    public async Task<IActionResult> OnPostCreateAsync(
        string? sku, string? name, string? nameAr, ProductType productType, Guid? categoryId, Guid baseUnitId, Guid? taxId,
        bool trackInventory, decimal? reorderLevel, string? barcode, decimal? price)
    {
        var input = new ProductInput(sku, name ?? string.Empty, nameAr, productType, categoryId, baseUnitId, taxId, trackInventory, reorderLevel);
        return await Done(await create.HandleAsync(new CreateProductCommand(input, barcode, price, null), HttpContext.RequestAborted), "Product created.");
    }

    public async Task<IActionResult> OnPostStatusAsync(Guid id, bool active) =>
        await Done(await setStatus.HandleAsync(new SetProductStatusCommand(id, active), HttpContext.RequestAborted), "Product updated.");

    public async Task<IActionResult> OnPostAddUnitAsync(Guid productId, Guid unitId, decimal conversionFactor, string? barcode) =>
        await Done(await addUnit.HandleAsync(new AddProductUnitCommand(productId, unitId, conversionFactor, barcode), HttpContext.RequestAborted), "Unit added.");

    public async Task<IActionResult> OnPostPriceAsync(Guid productId, Guid unitId, decimal price, decimal? minPrice) =>
        await Done(await setPrice.HandleAsync(new SetProductPriceCommand(productId, unitId, price, minPrice), HttpContext.RequestAborted), "Price saved.");

    private async Task<IActionResult> Done(Result result, string success)
    {
        Failed = result.IsFailure;
        Message = result.IsFailure ? result.Error.Message : success;
        if (result.IsFailure)
        {
            Details.AddRange(result.Error.Details?.SelectMany(d => d.Value) ?? []);
        }

        await LoadAsync(null);
        return Page();
    }

    private async Task LoadAsync(string? search)
    {
        Search = search;
        var access = await permissions.GetAccessAsync(HttpContext.RequestAborted);
        CanManage = access?.Has(Permissions.Products.Manage) == true;
        CanManagePrices = access?.Has(Permissions.Products.ManagePrices) == true;

        var products = await list.HandleAsync(new ListProductsQuery(search), HttpContext.RequestAborted);
        Products = products.IsSuccess ? products.Value : [];
        var units = await listUnits.HandleAsync(new ListUnitsQuery(), HttpContext.RequestAborted);
        Units = units.IsSuccess ? [.. units.Value.Where(u => u.Status == RecordStatus.Active)] : [];
        var categories = await listCategories.HandleAsync(new ListCategoriesQuery(), HttpContext.RequestAborted);
        Categories = categories.IsSuccess ? [.. categories.Value.Where(c => c.Status == RecordStatus.Active)] : [];

        // Taxes are a separate module and permission: a member without them simply gets no tax choice.
        if (access?.IsVisible(ModuleCodes.Taxes, Permissions.Taxes.View) == true)
        {
            var taxes = await listTaxes.HandleAsync(new ListTaxesQuery(), HttpContext.RequestAborted);
            Taxes = taxes.IsSuccess ? [.. taxes.Value.Where(t => t.Status == RecordStatus.Active)] : [];
        }
    }
}
