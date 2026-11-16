using Bmp.Application.Abstractions;
using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Branches;
using Bmp.Application.Inventory;
using Bmp.Domain.Common;
using Bmp.Domain.Inventory;
using Microsoft.AspNetCore.Mvc;

namespace Bmp.Web.Pages.Inventory.Counts;

public sealed class IndexModel(
    IPermissionService permissions,
    IHandler<ListCountsQuery, Result<IReadOnlyList<CountSummary>>> list,
    IHandler<ListWarehousesQuery, Result<IReadOnlyList<WarehouseView>>> listWarehouses,
    IHandler<CreateCountCommand, Result<Guid>> create) : BmpPageModel(permissions)
{
    public IReadOnlyList<CountSummary> Items { get; private set; } = [];

    public IReadOnlyList<WarehouseView> Warehouses { get; private set; } = [];

    [BindProperty(SupportsGet = true)]
    public StockCountStatus? Status { get; set; }

    [BindProperty]
    public Guid WarehouseId { get; set; }

    public Task OnGetAsync() => LoadAsync();

    public async Task<IActionResult> OnPostCreateAsync()
    {
        await LoadAccessAsync();
        var created = await create.HandleAsync(new CreateCountCommand(WarehouseId), Ct);
        if (Show(created, "Count created."))
        {
            return RedirectToPage("Details", new { id = created.Value });
        }

        await LoadAsync();
        return Page();
    }

    private async Task LoadAsync()
    {
        await LoadAccessAsync();
        var items = await list.HandleAsync(new ListCountsQuery(Status), Ct);
        Items = items.IsSuccess ? items.Value : [];
        var warehouses = await listWarehouses.HandleAsync(new ListWarehousesQuery(), Ct);
        Warehouses = warehouses.IsSuccess ? [.. warehouses.Value.Where(w => w.Status == Bmp.Domain.Core.RecordStatus.Active)] : [];
        if (WarehouseId == Guid.Empty && Warehouses.Count > 0)
        {
            WarehouseId = Warehouses[0].Id;
        }
    }
}
