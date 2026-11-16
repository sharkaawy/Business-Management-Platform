using Bmp.Application.Abstractions;
using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Authorization;
using Bmp.Application.Catalog;
using Bmp.Domain.Common;
using Bmp.Domain.Core;
using Microsoft.AspNetCore.Mvc;

namespace Bmp.Web.Pages.Products;

public sealed class EditModel(
    IPermissionService permissions,
    IHandler<GetProductQuery, Result<ProductView>> get,
    IHandler<ListUnitsQuery, Result<IReadOnlyList<UnitView>>> listUnits,
    IHandler<ListCategoriesQuery, Result<IReadOnlyList<CategoryView>>> listCategories,
    IHandler<ListTaxesQuery, Result<IReadOnlyList<TaxView>>> listTaxes,
    IHandler<UpdateProductCommand, Result> update,
    IHandler<SetProductBarcodeCommand, Result> setBarcode,
    IHandler<RemoveProductUnitCommand, Result> removeUnit) : BmpPageModel(permissions)
{
    public ProductView? Product { get; private set; }

    public IReadOnlyList<UnitView> Units { get; private set; } = [];

    public IReadOnlyList<CategoryView> Categories { get; private set; } = [];

    public IReadOnlyList<TaxView> Taxes { get; private set; } = [];

    [BindProperty(SupportsGet = true)]
    public Guid Id { get; set; }

    [BindProperty]
    public string? Sku { get; set; }

    [BindProperty]
    public string? Name { get; set; }

    [BindProperty]
    public string? NameAr { get; set; }

    [BindProperty]
    public ProductType ProductType { get; set; }

    [BindProperty]
    public Guid? CategoryId { get; set; }

    [BindProperty]
    public Guid BaseUnitId { get; set; }

    [BindProperty]
    public Guid? TaxId { get; set; }

    [BindProperty]
    public bool TrackInventory { get; set; }

    [BindProperty]
    public decimal? ReorderLevel { get; set; }

    public async Task<IActionResult> OnGetAsync()
    {
        await LoadAsync(prefill: true);
        return Product is null ? NotFound() : Page();
    }

    public async Task<IActionResult> OnPostSaveAsync()
    {
        await LoadAccessAsync();
        var input = new ProductInput(Sku, Name ?? string.Empty, NameAr, ProductType, CategoryId, BaseUnitId, TaxId, TrackInventory, ReorderLevel);
        return await ActAsync(await update.HandleAsync(new UpdateProductCommand(Id, input), Ct), "Product saved.", keepForm: true);
    }

    public async Task<IActionResult> OnPostBarcodeAsync(Guid unitId, string? barcode)
    {
        await LoadAccessAsync();
        return await ActAsync(await setBarcode.HandleAsync(new SetProductBarcodeCommand(Id, unitId, barcode), Ct), "Barcode saved.");
    }

    public async Task<IActionResult> OnPostRemoveUnitAsync(Guid unitId)
    {
        await LoadAccessAsync();
        return await ActAsync(await removeUnit.HandleAsync(new RemoveProductUnitCommand(Id, unitId), Ct), "Unit removed.");
    }

    private async Task<IActionResult> ActAsync(Result result, string success, bool keepForm = false)
    {
        var ok = Show(result, success);
        await LoadAsync(prefill: ok || !keepForm);
        return Product is null ? NotFound() : Page();
    }

    private async Task LoadAsync(bool prefill)
    {
        await LoadAccessAsync();
        var result = await get.HandleAsync(new GetProductQuery(Id), Ct);
        Product = result.IsSuccess ? result.Value : null;
        var units = await listUnits.HandleAsync(new ListUnitsQuery(), Ct);
        Units = units.IsSuccess ? [.. units.Value.Where(u => u.Status == RecordStatus.Active)] : [];
        var categories = await listCategories.HandleAsync(new ListCategoriesQuery(), Ct);
        Categories = categories.IsSuccess ? [.. categories.Value.Where(c => c.Status == RecordStatus.Active)] : [];
        if (Can(Permissions.Taxes.View))
        {
            var taxes = await listTaxes.HandleAsync(new ListTaxesQuery(), Ct);
            Taxes = taxes.IsSuccess ? [.. taxes.Value.Where(t => t.Status == RecordStatus.Active)] : [];
        }

        if (prefill && Product is { } p)
        {
            (Sku, Name, NameAr, ProductType, CategoryId, BaseUnitId, TaxId, TrackInventory, ReorderLevel) =
                (p.Sku, p.Name, p.NameAr, p.ProductType, p.CategoryId, p.BaseUnitId, p.TaxId, p.TrackInventory, p.ReorderLevel);
        }
    }
}
