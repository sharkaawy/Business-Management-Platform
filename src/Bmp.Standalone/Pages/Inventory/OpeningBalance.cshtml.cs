using Bmp.Application.Abstractions;
using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Branches;
using Bmp.Application.Catalog;
using Bmp.Application.Inventory;
using Bmp.Domain.Common;
using Bmp.Web.Pages.Shared;
using Microsoft.AspNetCore.Mvc;

namespace Bmp.Web.Pages.Inventory;

public sealed class OpeningBalanceModel(
    IPermissionService permissions,
    IHandler<ListWarehousesQuery, Result<IReadOnlyList<WarehouseView>>> listWarehouses,
    IHandler<ListProductsQuery, Result<IReadOnlyList<ProductView>>> listProducts,
    IHandler<PostOpeningBalanceCommand, Result<Guid>> post) : BmpPageModel(permissions)
{
    public IReadOnlyList<WarehouseView> Warehouses { get; private set; } = [];

    public IReadOnlyList<LineOption> Options { get; private set; } = [];

    [BindProperty]
    public Guid WarehouseId { get; set; }

    [BindProperty]
    public List<LineForm> Lines { get; set; } = [];

    public async Task OnGetAsync()
    {
        Lines = LineOptions.Pad(null, 8);
        await LoadAsync();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        await LoadAccessAsync();
        var lines = LineMapping.ToStockLines(Lines);
        if (lines.IsFailure)
        {
            Show(lines, string.Empty);
        }
        else
        {
            var posted = await post.HandleAsync(new PostOpeningBalanceCommand(WarehouseId, lines.Value), Ct);
            if (Show(posted, "Opening balance posted."))
            {
                return RedirectToPage("Adjustments/Details", new { id = posted.Value });
            }
        }

        Lines = LineOptions.Pad(Lines, 8);
        await LoadAsync();
        return Page();
    }

    private async Task LoadAsync()
    {
        await LoadAccessAsync();
        var warehouses = await listWarehouses.HandleAsync(new ListWarehousesQuery(), Ct);
        Warehouses = warehouses.IsSuccess ? [.. warehouses.Value.Where(w => w.Status == Bmp.Domain.Core.RecordStatus.Active)] : [];
        var products = await listProducts.HandleAsync(new ListProductsQuery(), Ct);
        Options = products.IsSuccess ? LineOptions.From(products.Value, trackedOnly: true) : [];
        if (WarehouseId == Guid.Empty && Warehouses.Count > 0)
        {
            WarehouseId = Warehouses[0].Id;
        }
    }
}
