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

namespace Bmp.Web.Pages.Purchasing.Invoices;

public sealed class IndexModel(
    IPermissionService permissions,
    IHandler<ListPurchaseInvoicesQuery, Result<IReadOnlyList<PurchaseInvoiceSummary>>> list,
    IHandler<ListBranchesQuery, Result<IReadOnlyList<BranchView>>> listBranches,
    IHandler<ListWarehousesQuery, Result<IReadOnlyList<WarehouseView>>> listWarehouses,
    IHandler<ListSuppliersQuery, Result<IReadOnlyList<SupplierView>>> listSuppliers,
    IHandler<ListProductsQuery, Result<IReadOnlyList<ProductView>>> listProducts,
    IHandler<ListTaxesQuery, Result<IReadOnlyList<TaxView>>> listTaxes,
    IHandler<GetPurchaseOrderQuery, Result<PurchaseOrderView>> getOrder,
    IHandler<CreatePurchaseInvoiceCommand, Result<Guid>> create) : BmpPageModel(permissions)
{
    public IReadOnlyList<PurchaseInvoiceSummary> Items { get; private set; } = [];

    public IReadOnlyList<BranchView> Branches { get; private set; } = [];

    public IReadOnlyList<WarehouseView> Warehouses { get; private set; } = [];

    public IReadOnlyList<SupplierView> Suppliers { get; private set; } = [];

    public IReadOnlyList<LineOption> Options { get; private set; } = [];

    public IReadOnlyList<TaxOption> Taxes { get; private set; } = [];

    public string? FromOrderNumber { get; private set; }

    [BindProperty(SupportsGet = true)]
    public PurchaseInvoiceStatus? Status { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? Search { get; set; }

    /// <summary>Set by "Receive this order": the form opens filled in from the order's remaining quantities.</summary>
    [BindProperty(SupportsGet = true)]
    public Guid? FromOrder { get; set; }

    [BindProperty]
    public Guid BranchId { get; set; }

    [BindProperty]
    public Guid SupplierId { get; set; }

    [BindProperty]
    public string? SupplierInvoiceNumber { get; set; }

    [BindProperty]
    public DateOnly? SupplierInvoiceDate { get; set; }

    [BindProperty]
    public DateOnly? InvoiceDate { get; set; }

    [BindProperty]
    public DateOnly? DueDate { get; set; }

    [BindProperty]
    public Guid? WarehouseId { get; set; }

    [BindProperty]
    public Guid? PurchaseOrderId { get; set; }

    [BindProperty]
    public string? Notes { get; set; }

    [BindProperty]
    public List<InvoiceLineForm> Lines { get; set; } = [];

    public async Task OnGetAsync()
    {
        await LoadAsync();
        if (FromOrder is { } orderId)
        {
            await PrefillFromOrderAsync(orderId);
        }

        Lines = InvoiceLineForm.Pad(Lines, 6);
    }

    public async Task<IActionResult> OnPostCreateAsync()
    {
        await LoadAccessAsync();
        var lines = InvoiceLineForm.ToLines(Lines);
        if (lines.IsFailure)
        {
            Show(lines, string.Empty);
        }
        else
        {
            var created = await create.HandleAsync(
                new CreatePurchaseInvoiceCommand(
                    BranchId, SupplierId, SupplierInvoiceNumber ?? string.Empty, SupplierInvoiceDate, InvoiceDate, DueDate,
                    WarehouseId, PurchaseOrderId, Notes, lines.Value),
                Ct);
            if (Show(created, "Invoice saved as a draft."))
            {
                return RedirectToPage("Details", new { id = created.Value });
            }
        }

        await LoadAsync();
        Lines = InvoiceLineForm.Pad(Lines, 6);
        return Page();
    }

    private async Task PrefillFromOrderAsync(Guid orderId)
    {
        var order = await getOrder.HandleAsync(new GetPurchaseOrderQuery(orderId), Ct);
        if (order.IsFailure)
        {
            Show(order, string.Empty);
            return;
        }

        var o = order.Value;
        FromOrderNumber = o.Number;
        PurchaseOrderId = o.Id;
        SupplierId = o.SupplierId;
        BranchId = o.BranchId;
        WarehouseId = o.WarehouseId;
        Lines = [.. o.Lines
            .Where(l => l.ReceivedBaseQuantity < l.BaseQuantity)
            .Select(l => new InvoiceLineForm
            {
                Option = LineForm.Join(l.ProductId, l.UnitId),
                // what is still to come, back in the line's own unit
                Quantity = Bmp.Domain.Common.Quantity.Of(l.BaseQuantity - l.ReceivedBaseQuantity).ToBase(l.Quantity / l.BaseQuantity).Value,
                Cost = l.UnitCost,
                OrderItemId = l.Id,
            })];
    }

    private async Task LoadAsync()
    {
        await LoadAccessAsync();
        var items = await list.HandleAsync(new ListPurchaseInvoicesQuery(Status, null, Search), Ct);
        Items = items.IsSuccess ? items.Value : [];
        var branches = await listBranches.HandleAsync(new ListBranchesQuery(), Ct);
        Branches = branches.IsSuccess ? [.. branches.Value.Where(b => b.Status == RecordStatus.Active)] : [];
        var warehouses = await listWarehouses.HandleAsync(new ListWarehousesQuery(), Ct);
        Warehouses = warehouses.IsSuccess ? [.. warehouses.Value.Where(w => w.Status == RecordStatus.Active)] : [];
        var suppliers = await listSuppliers.HandleAsync(new ListSuppliersQuery(), Ct);
        Suppliers = suppliers.IsSuccess ? [.. suppliers.Value.Where(s => s.Status == RecordStatus.Active)] : [];
        var products = await listProducts.HandleAsync(new ListProductsQuery(), Ct);
        Options = products.IsSuccess ? LineOptions.From(products.Value, trackedOnly: false) : [];
        if (Can(Bmp.Application.Authorization.Permissions.Taxes.View))
        {
            var taxes = await listTaxes.HandleAsync(new ListTaxesQuery(), Ct);
            Taxes = taxes.IsSuccess
                ? [.. taxes.Value.Where(t => t.Status == RecordStatus.Active).Select(t => new TaxOption(t.Id, t.CurrentRate is null ? t.Code : $"{t.Code} ({t.CurrentRate:0.####}%)"))]
                : [];
        }

        if (BranchId == Guid.Empty && Branches.Count > 0)
        {
            BranchId = Branches.FirstOrDefault(b => b.IsMain)?.Id ?? Branches[0].Id;
        }
    }
}
