using Bmp.Application.Abstractions;
using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Branches;
using Bmp.Application.Inventory;
using Bmp.Domain.Common;
using Microsoft.AspNetCore.Mvc;

namespace Bmp.Web.Pages.Inventory;

public sealed class OnHandModel(
    IPermissionService permissions,
    IHandler<StockOnHandQuery, Result<IReadOnlyList<StockOnHandRow>>> query,
    IHandler<ListWarehousesQuery, Result<IReadOnlyList<WarehouseView>>> listWarehouses) : BmpPageModel(permissions)
{
    public IReadOnlyList<StockOnHandRow> Rows { get; private set; } = [];

    public IReadOnlyList<WarehouseView> Warehouses { get; private set; } = [];

    [BindProperty(SupportsGet = true)]
    public Guid? WarehouseId { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? Search { get; set; }

    [BindProperty(SupportsGet = true)]
    public bool OnlyNegative { get; set; }

    [BindProperty(SupportsGet = true)]
    public bool OnlyBelowReorder { get; set; }

    public bool ShowsCost => Rows.Any(r => r.Value is not null);

    public async Task OnGetAsync()
    {
        await LoadAccessAsync();
        var rows = await query.HandleAsync(new StockOnHandQuery(WarehouseId, null, null, Search, OnlyNegative, OnlyBelowReorder), Ct);
        Rows = rows.IsSuccess ? rows.Value : [];
        var warehouses = await listWarehouses.HandleAsync(new ListWarehousesQuery(), Ct);
        Warehouses = warehouses.IsSuccess ? warehouses.Value : [];
    }
}
