using Bmp.Application.Abstractions;
using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Authorization;
using Bmp.Application.Branches;
using Bmp.Application.Catalog;
using Bmp.Application.Inventory;
using Bmp.Domain.Common;
using Bmp.Domain.Inventory;
using Bmp.Web.Pages.Shared;
using Microsoft.AspNetCore.Mvc;

namespace Bmp.Web.Pages.Inventory.Adjustments;

public sealed class IndexModel(
    IPermissionService permissions,
    IHandler<ListAdjustmentsQuery, Result<IReadOnlyList<AdjustmentSummary>>> list,
    IHandler<ListWarehousesQuery, Result<IReadOnlyList<WarehouseView>>> listWarehouses,
    IHandler<ListProductsQuery, Result<IReadOnlyList<ProductView>>> listProducts,
    IHandler<CreateAdjustmentCommand, Result<Guid>> create) : BmpPageModel(permissions)
{
    public IReadOnlyList<AdjustmentSummary> Items { get; private set; } = [];

    public IReadOnlyList<WarehouseView> Warehouses { get; private set; } = [];

    public IReadOnlyList<LineOption> Options { get; private set; } = [];

    [BindProperty(SupportsGet = true)]
    public AdjustmentStatus? Status { get; set; }

    [BindProperty]
    public Guid WarehouseId { get; set; }

    [BindProperty]
    public AdjustmentReason Reason { get; set; } = AdjustmentReason.Correction;

    [BindProperty]
    public string? ReasonNote { get; set; }

    [BindProperty]
    public List<LineForm> Lines { get; set; } = [];

    /// <summary>The reasons a person can pick; Opening and Count are made by the opening-balance and count pages (ADJ-1).</summary>
    public static IReadOnlyList<AdjustmentReason> ManualReasons { get; } =
        [AdjustmentReason.Damage, AdjustmentReason.Loss, AdjustmentReason.Expiry, AdjustmentReason.Found, AdjustmentReason.Correction, AdjustmentReason.Other];

    public async Task OnGetAsync()
    {
        Lines = LineOptions.Pad(null, 5);
        await LoadAsync();
    }

    public async Task<IActionResult> OnPostCreateAsync()
    {
        await LoadAccessAsync();
        var lines = LineMapping.ToStockLines(Lines);
        if (lines.IsFailure)
        {
            Show(lines, string.Empty);
        }
        else
        {
            var created = await create.HandleAsync(new CreateAdjustmentCommand(WarehouseId, Reason, ReasonNote, lines.Value), Ct);
            if (Show(created, "Adjustment created."))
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
        var items = await list.HandleAsync(new ListAdjustmentsQuery(Status), Ct);
        Items = items.IsSuccess ? items.Value : [];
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
