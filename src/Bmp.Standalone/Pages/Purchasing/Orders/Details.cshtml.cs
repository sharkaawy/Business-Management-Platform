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

public sealed class DetailsModel(
    IPermissionService permissions,
    IHandler<GetPurchaseOrderQuery, Result<PurchaseOrderView>> get,
    IHandler<ListWarehousesQuery, Result<IReadOnlyList<WarehouseView>>> listWarehouses,
    IHandler<ListProductsQuery, Result<IReadOnlyList<ProductView>>> listProducts,
    IHandler<RevisePurchaseOrderCommand, Result> revise,
    IHandler<ApprovePurchaseOrderCommand, Result> approve,
    IHandler<CancelPurchaseOrderCommand, Result> cancel,
    IHandler<ClosePurchaseOrderCommand, Result> close) : BmpPageModel(permissions)
{
    public PurchaseOrderView? Order { get; private set; }

    public IReadOnlyList<WarehouseView> Warehouses { get; private set; } = [];

    public IReadOnlyList<LineOption> Options { get; private set; } = [];

    [BindProperty(SupportsGet = true)]
    public Guid Id { get; set; }

    [BindProperty]
    public Guid? WarehouseId { get; set; }

    [BindProperty]
    public DateOnly OrderDate { get; set; }

    [BindProperty]
    public DateOnly? ExpectedDate { get; set; }

    [BindProperty]
    public string? Notes { get; set; }

    [BindProperty]
    public List<LineForm> Lines { get; set; } = [];

    public async Task<IActionResult> OnGetAsync()
    {
        await LoadAsync(prefill: true);
        return Order is null ? NotFound() : Page();
    }

    public Task<IActionResult> OnPostReviseAsync() => Act(async () =>
    {
        var lines = LineMapping.ToPurchaseLines(Lines);
        return lines.IsFailure ? lines.Error : await revise.HandleAsync(new RevisePurchaseOrderCommand(Id, WarehouseId, OrderDate, ExpectedDate, Notes, lines.Value), Ct);
    }, "Draft saved.", keepForm: true);

    public Task<IActionResult> OnPostApproveAsync() => Act(() => approve.HandleAsync(new ApprovePurchaseOrderCommand(Id), Ct), "Approved.");

    public Task<IActionResult> OnPostCancelAsync() => Act(() => cancel.HandleAsync(new CancelPurchaseOrderCommand(Id), Ct), "Cancelled.");

    public Task<IActionResult> OnPostCloseAsync() => Act(() => close.HandleAsync(new ClosePurchaseOrderCommand(Id), Ct), "Closed.");

    private async Task<IActionResult> Act(Func<Task<Result>> action, string success, bool keepForm = false)
    {
        await LoadAccessAsync();
        var ok = Show(await action(), success);
        await LoadAsync(prefill: ok || !keepForm);
        return Order is null ? NotFound() : Page();
    }

    private async Task LoadAsync(bool prefill)
    {
        await LoadAccessAsync();
        var result = await get.HandleAsync(new GetPurchaseOrderQuery(Id), Ct);
        Order = result.IsSuccess ? result.Value : null;
        var warehouses = await listWarehouses.HandleAsync(new ListWarehousesQuery(), Ct);
        Warehouses = warehouses.IsSuccess ? [.. warehouses.Value.Where(w => w.Status == RecordStatus.Active)] : [];
        var products = await listProducts.HandleAsync(new ListProductsQuery(), Ct);
        Options = products.IsSuccess ? LineOptions.From(products.Value, trackedOnly: false) : [];

        if (Order is { Status: PurchaseOrderStatus.Draft } draft)
        {
            if (prefill)
            {
                WarehouseId = draft.WarehouseId;
                OrderDate = draft.OrderDate;
                ExpectedDate = draft.ExpectedDate;
                Notes = draft.Notes;
                Lines = LineOptions.Pad(draft.Lines.Select(l => new LineForm { Option = LineForm.Join(l.ProductId, l.UnitId), Quantity = l.Quantity, Cost = l.UnitCost }), 5);
            }
            else
            {
                Lines = LineOptions.Pad(Lines, 5);
            }
        }
    }
}
