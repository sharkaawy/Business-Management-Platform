using Bmp.Application.Abstractions;
using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Branches;
using Bmp.Application.Catalog;
using Bmp.Application.Purchasing;
using Bmp.Domain.Common;
using Bmp.Domain.Core;
using Bmp.Domain.Purchasing;
using Bmp.Web.Pages.Shared;
using Microsoft.AspNetCore.Mvc;

namespace Bmp.Web.Pages.Purchasing.Orders;

public sealed class IndexModel(
    IPermissionService permissions,
    IHandler<ListPurchaseOrdersQuery, Result<IReadOnlyList<PurchaseOrderSummary>>> list,
    IHandler<ListBranchesQuery, Result<IReadOnlyList<BranchView>>> listBranches,
    IHandler<ListWarehousesQuery, Result<IReadOnlyList<WarehouseView>>> listWarehouses,
    IHandler<ListSuppliersQuery, Result<IReadOnlyList<SupplierView>>> listSuppliers,
    IHandler<ListProductsQuery, Result<IReadOnlyList<ProductView>>> listProducts,
    IHandler<CreatePurchaseOrderCommand, Result<Guid>> create) : BmpPageModel(permissions)
{
    public IReadOnlyList<PurchaseOrderSummary> Items { get; private set; } = [];

    public IReadOnlyList<BranchView> Branches { get; private set; } = [];

    public IReadOnlyList<WarehouseView> Warehouses { get; private set; } = [];

    public IReadOnlyList<SupplierView> Suppliers { get; private set; } = [];

    public IReadOnlyList<LineOption> Options { get; private set; } = [];

    [BindProperty(SupportsGet = true)]
    public PurchaseOrderStatus? Status { get; set; }

    [BindProperty]
    public Guid BranchId { get; set; }

    [BindProperty]
    public Guid SupplierId { get; set; }

    [BindProperty]
    public Guid? WarehouseId { get; set; }

    [BindProperty]
    public DateOnly? OrderDate { get; set; }

    [BindProperty]
    public DateOnly? ExpectedDate { get; set; }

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
        var lines = LineMapping.ToPurchaseLines(Lines);
        if (lines.IsFailure)
        {
            Show(lines, string.Empty);
        }
        else
        {
            var created = await create.HandleAsync(new CreatePurchaseOrderCommand(BranchId, SupplierId, WarehouseId, OrderDate, ExpectedDate, Notes, lines.Value), Ct);
            if (Show(created, "Purchase order created."))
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
        var items = await list.HandleAsync(new ListPurchaseOrdersQuery(Status), Ct);
        Items = items.IsSuccess ? items.Value : [];
        var branches = await listBranches.HandleAsync(new ListBranchesQuery(), Ct);
        Branches = branches.IsSuccess ? [.. branches.Value.Where(b => b.Status == RecordStatus.Active)] : [];
        var warehouses = await listWarehouses.HandleAsync(new ListWarehousesQuery(), Ct);
        Warehouses = warehouses.IsSuccess ? [.. warehouses.Value.Where(w => w.Status == RecordStatus.Active)] : [];
        var suppliers = await listSuppliers.HandleAsync(new ListSuppliersQuery(), Ct);
        Suppliers = suppliers.IsSuccess ? [.. suppliers.Value.Where(s => s.Status == RecordStatus.Active)] : [];
        var products = await listProducts.HandleAsync(new ListProductsQuery(), Ct);
        Options = products.IsSuccess ? LineOptions.From(products.Value, trackedOnly: false) : [];

        if (BranchId == Guid.Empty && Branches.Count > 0)
        {
            BranchId = Branches.FirstOrDefault(b => b.IsMain)?.Id ?? Branches[0].Id;
        }
    }
}
