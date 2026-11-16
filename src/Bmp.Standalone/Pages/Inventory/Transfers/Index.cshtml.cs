using Bmp.Application.Abstractions;
using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Branches;
using Bmp.Application.Catalog;
using Bmp.Application.Inventory;
using Bmp.Domain.Common;
using Bmp.Domain.Inventory;
using Bmp.Web.Pages.Shared;
using Microsoft.AspNetCore.Mvc;

namespace Bmp.Web.Pages.Inventory.Transfers;

public sealed class IndexModel(
    IPermissionService permissions,
    IHandler<ListTransfersQuery, Result<IReadOnlyList<TransferSummary>>> list,
    IHandler<ListWarehousesQuery, Result<IReadOnlyList<WarehouseView>>> listWarehouses,
    IHandler<ListProductsQuery, Result<IReadOnlyList<ProductView>>> listProducts,
    IHandler<CreateTransferCommand, Result<Guid>> create) : BmpPageModel(permissions)
{
    public IReadOnlyList<TransferSummary> Items { get; private set; } = [];

    public IReadOnlyList<WarehouseView> Warehouses { get; private set; } = [];

    public IReadOnlyList<LineOption> Options { get; private set; } = [];

    [BindProperty(SupportsGet = true)]
    public TransferStatus? Status { get; set; }

    [BindProperty]
    public Guid SourceWarehouseId { get; set; }

    [BindProperty]
    public Guid DestinationWarehouseId { get; set; }

    [BindProperty]
    public DateOnly? Date { get; set; }

    [BindProperty]
    public string? Notes { get; set; }

    [BindProperty]
    public List<LineForm> Lines { get; set; } = [];

    public async Task OnGetAsync()
    {
        Lines = LineOptions.Pad(null, 5);
        await LoadAsync();
    }

    public async Task<IActionResult> OnPostCreateAsync()
    {
        await LoadAccessAsync();
        var lines = LineMapping.ToTransferLines(Lines);
        if (lines.IsFailure)
        {
            Show(lines, string.Empty);
        }
        else
        {
            var created = await create.HandleAsync(new CreateTransferCommand(SourceWarehouseId, DestinationWarehouseId, Date, Notes, lines.Value), Ct);
            if (Show(created, "Transfer created."))
            {
                return RedirectToPage("Details", new { id = created.Value });
            }
        }

        Lines = LineOptions.Pad(Lines, 5);
        await LoadAsync();
        return Page();
    }

    private async Task LoadAsync()
    {
        await LoadAccessAsync();
        var items = await list.HandleAsync(new ListTransfersQuery(Status), Ct);
        Items = items.IsSuccess ? items.Value : [];
        var warehouses = await listWarehouses.HandleAsync(new ListWarehousesQuery(), Ct);
        Warehouses = warehouses.IsSuccess ? [.. warehouses.Value.Where(w => w.Status == Bmp.Domain.Core.RecordStatus.Active)] : [];
        var products = await listProducts.HandleAsync(new ListProductsQuery(), Ct);
        Options = products.IsSuccess ? LineOptions.From(products.Value, trackedOnly: true) : [];
        if (SourceWarehouseId == Guid.Empty && Warehouses.Count > 0)
        {
            SourceWarehouseId = Warehouses[0].Id;
            DestinationWarehouseId = Warehouses.Count > 1 ? Warehouses[1].Id : Warehouses[0].Id;
        }
    }
}
