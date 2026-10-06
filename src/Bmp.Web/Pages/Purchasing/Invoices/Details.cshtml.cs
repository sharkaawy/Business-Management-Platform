using Bmp.Application.Abstractions;
using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Authorization;
using Bmp.Application.Branches;
using Bmp.Application.Catalog;
using Bmp.Application.Purchasing;
using Bmp.Domain.Common;
using Bmp.Domain.Core;
using Bmp.Domain.Purchasing;
using Bmp.Web.Pages.Shared;
using Microsoft.AspNetCore.Mvc;

namespace Bmp.Web.Pages.Purchasing.Invoices;

public sealed class DetailsModel(
    IPermissionService permissions,
    IHandler<GetPurchaseInvoiceQuery, Result<PurchaseInvoiceView>> get,
    IHandler<ListWarehousesQuery, Result<IReadOnlyList<WarehouseView>>> listWarehouses,
    IHandler<ListProductsQuery, Result<IReadOnlyList<ProductView>>> listProducts,
    IHandler<ListTaxesQuery, Result<IReadOnlyList<TaxView>>> listTaxes,
    IHandler<RevisePurchaseInvoiceCommand, Result> revise,
    IHandler<PostPurchaseInvoiceCommand, Result> post,
    IHandler<DeletePurchaseInvoiceCommand, Result> delete) : BmpPageModel(permissions)
{
    public PurchaseInvoiceView? Invoice { get; private set; }

    public IReadOnlyList<WarehouseView> Warehouses { get; private set; } = [];

    public IReadOnlyList<LineOption> Options { get; private set; } = [];

    public IReadOnlyList<TaxOption> Taxes { get; private set; } = [];

    public IReadOnlyDictionary<Guid, string> TaxNames { get; private set; } = new Dictionary<Guid, string>();

    [BindProperty(SupportsGet = true)]
    public Guid Id { get; set; }

    [BindProperty]
    public string? SupplierInvoiceNumber { get; set; }

    [BindProperty]
    public DateOnly SupplierInvoiceDate { get; set; }

    [BindProperty]
    public DateOnly InvoiceDate { get; set; }

    [BindProperty]
    public DateOnly DueDate { get; set; }

    [BindProperty]
    public Guid? WarehouseId { get; set; }

    [BindProperty]
    public string? Notes { get; set; }

    [BindProperty]
    public List<InvoiceLineForm> Lines { get; set; } = [];

    public async Task<IActionResult> OnGetAsync()
    {
        await LoadAsync(prefill: true);
        return Invoice is null ? NotFound() : Page();
    }

    public async Task<IActionResult> OnPostReviseAsync()
    {
        await LoadAccessAsync();
        var lines = InvoiceLineForm.ToLines(Lines);
        var result = lines.IsFailure
            ? (Result)lines.Error
            : await revise.HandleAsync(
                new RevisePurchaseInvoiceCommand(Id, SupplierInvoiceNumber ?? string.Empty, SupplierInvoiceDate, InvoiceDate, DueDate, WarehouseId, Invoice?.PurchaseOrderId ?? await OrderOfAsync(), Notes, lines.Value), Ct);
        return await ActAsync(result, "Draft saved.", keepForm: true);
    }

    public async Task<IActionResult> OnPostPostAsync()
    {
        await LoadAccessAsync();
        return await ActAsync(await post.HandleAsync(new PostPurchaseInvoiceCommand(Id), Ct), "Posted: the invoice is numbered and the stock received.");
    }

    public async Task<IActionResult> OnPostDeleteAsync()
    {
        await LoadAccessAsync();
        var result = await delete.HandleAsync(new DeletePurchaseInvoiceCommand(Id), Ct);
        if (result.IsSuccess)
        {
            return RedirectToPage("Index");
        }

        return await ActAsync(result, string.Empty);
    }

    private async Task<Guid?> OrderOfAsync()
    {
        var current = await get.HandleAsync(new GetPurchaseInvoiceQuery(Id), Ct);
        return current.IsSuccess ? current.Value.PurchaseOrderId : null;
    }

    private async Task<IActionResult> ActAsync(Result result, string success, bool keepForm = false)
    {
        var ok = Show(result, success);
        await LoadAsync(prefill: ok || !keepForm);
        return Invoice is null ? NotFound() : Page();
    }

    private async Task LoadAsync(bool prefill)
    {
        await LoadAccessAsync();
        var result = await get.HandleAsync(new GetPurchaseInvoiceQuery(Id), Ct);
        Invoice = result.IsSuccess ? result.Value : null;
        var warehouses = await listWarehouses.HandleAsync(new ListWarehousesQuery(), Ct);
        Warehouses = warehouses.IsSuccess ? [.. warehouses.Value.Where(w => w.Status == RecordStatus.Active)] : [];
        var products = await listProducts.HandleAsync(new ListProductsQuery(), Ct);
        Options = products.IsSuccess ? LineOptions.From(products.Value, trackedOnly: false) : [];
        if (Can(Permissions.Taxes.View))
        {
            var taxes = await listTaxes.HandleAsync(new ListTaxesQuery(), Ct);
            if (taxes.IsSuccess)
            {
                Taxes = [.. taxes.Value.Where(t => t.Status == RecordStatus.Active).Select(t => new TaxOption(t.Id, t.CurrentRate is null ? t.Code : $"{t.Code} ({t.CurrentRate:0.####}%)"))];
                TaxNames = taxes.Value.ToDictionary(t => t.Id, t => t.Code);
            }
        }

        if (Invoice is { Status: PurchaseInvoiceStatus.Draft } draft)
        {
            if (prefill)
            {
                (SupplierInvoiceNumber, SupplierInvoiceDate, InvoiceDate, DueDate, WarehouseId, Notes) =
                    (draft.SupplierInvoiceNumber, draft.SupplierInvoiceDate, draft.InvoiceDate, draft.DueDate, draft.WarehouseId, draft.Notes);
                Lines = InvoiceLineForm.Pad(draft.Lines.Select(l => new InvoiceLineForm
                {
                    Option = l.ProductId is { } p && l.UnitId is { } u ? LineForm.Join(p, u) : null,
                    Description = l.ProductId is null ? l.Description : null,
                    Quantity = l.Quantity,
                    Cost = l.UnitCost,
                    Discount = l.DiscountAmount == 0 ? null : l.DiscountAmount,
                    TaxId = l.TaxId,
                    OrderItemId = l.PurchaseOrderItemId,
                }), 6);
            }
            else
            {
                Lines = InvoiceLineForm.Pad(Lines, 6);
            }
        }
    }
}
