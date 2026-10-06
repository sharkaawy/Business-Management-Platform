using Bmp.Application.Abstractions;
using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Branches;
using Bmp.Application.Inventory;
using Bmp.Domain.Common;
using Microsoft.AspNetCore.Mvc;

namespace Bmp.Web.Pages.Inventory;

public sealed class ValuationModel(
    IPermissionService permissions,
    IHandler<StockValuationQuery, Result<StockValuationReport>> query,
    IHandler<ListWarehousesQuery, Result<IReadOnlyList<WarehouseView>>> listWarehouses) : BmpPageModel(permissions)
{
    public StockValuationReport? Report { get; private set; }

    public IReadOnlyList<WarehouseView> Warehouses { get; private set; } = [];

    [BindProperty(SupportsGet = true)]
    public Guid? WarehouseId { get; set; }

    public async Task OnGetAsync()
    {
        await LoadAccessAsync();
        var result = await query.HandleAsync(new StockValuationQuery(WarehouseId), Ct);
        Report = result.IsSuccess ? result.Value : null;
        var warehouses = await listWarehouses.HandleAsync(new ListWarehousesQuery(), Ct);
        Warehouses = warehouses.IsSuccess ? warehouses.Value : [];
    }
}
