using Bmp.Application.Abstractions;
using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Branches;
using Bmp.Application.Purchasing;
using Bmp.Domain.Common;
using Bmp.Domain.Core;
using Bmp.Domain.Purchasing;
using Microsoft.AspNetCore.Mvc;

namespace Bmp.Web.Pages.Purchasing.Returns;

/// <summary>One line of the return form: how much of an invoice line goes back, in that line's unit.</summary>
public sealed class ReturnInput
{
    public Guid ItemId { get; set; }

    public decimal? Quantity { get; set; }
}

public sealed class IndexModel(
    IPermissionService permissions,
    IHandler<ListPurchaseReturnsQuery, Result<IReadOnlyList<PurchaseReturnSummary>>> list,
    IHandler<GetPurchaseInvoiceQuery, Result<PurchaseInvoiceView>> getInvoice,
    IHandler<GetReturnableLinesQuery, Result<IReadOnlyList<ReturnableLine>>> returnable,
    IHandler<ListWarehousesQuery, Result<IReadOnlyList<WarehouseView>>> listWarehouses,
    IHandler<CreatePurchaseReturnCommand, Result<Guid>> create) : BmpPageModel(permissions)
{
    public IReadOnlyList<PurchaseReturnSummary> Items { get; private set; } = [];

    public PurchaseInvoiceView? Invoice { get; private set; }

    public IReadOnlyList<ReturnableLine> Lines { get; private set; } = [];

    public IReadOnlyList<WarehouseView> Warehouses { get; private set; } = [];

    [BindProperty(SupportsGet = true)]
    public PurchaseReturnStatus? Status { get; set; }

    /// <summary>Set by "Return goods" on an invoice: the page opens the return form for that invoice.</summary>
    [BindProperty(SupportsGet = true)]
    public Guid? InvoiceId { get; set; }

    [BindProperty]
    public Guid? WarehouseId { get; set; }

    [BindProperty]
    public DateOnly? ReturnDate { get; set; }

    [BindProperty]
    public string? Reason { get; set; }

    [BindProperty]
    public List<ReturnInput> Inputs { get; set; } = [];

    public Task OnGetAsync() => LoadAsync(prefill: true);

    public async Task<IActionResult> OnPostCreateAsync()
    {
        await LoadAccessAsync();
        var lines = Inputs.Where(i => i.Quantity is > 0).Select(i => new PurchaseReturnLine(i.ItemId, i.Quantity!.Value, null)).ToList();
        var created = await create.HandleAsync(new CreatePurchaseReturnCommand(InvoiceId ?? Guid.Empty, WarehouseId, ReturnDate, Reason, lines), Ct);
        if (Show(created, "Return saved as a draft."))
        {
            return RedirectToPage("Details", new { id = created.Value });
        }

        await LoadAsync(prefill: false);
        return Page();
    }

    private async Task LoadAsync(bool prefill)
    {
        await LoadAccessAsync();
        var items = await list.HandleAsync(new ListPurchaseReturnsQuery(Status), Ct);
        Items = items.IsSuccess ? items.Value : [];

        if (InvoiceId is { } id)
        {
            var invoice = await getInvoice.HandleAsync(new GetPurchaseInvoiceQuery(id), Ct);
            Invoice = invoice.IsSuccess ? invoice.Value : null;
            var lines = await returnable.HandleAsync(new GetReturnableLinesQuery(id), Ct);
            Lines = lines.IsSuccess ? lines.Value : [];
            var warehouses = await listWarehouses.HandleAsync(new ListWarehousesQuery(), Ct);
            Warehouses = warehouses.IsSuccess ? [.. warehouses.Value.Where(w => w.Status == RecordStatus.Active)] : [];
            if (prefill)
            {
                WarehouseId = Invoice?.WarehouseId;
            }

            Inputs = [.. Lines.Select(l => new ReturnInput { ItemId = l.ItemId, Quantity = Inputs.FirstOrDefault(i => i.ItemId == l.ItemId)?.Quantity })];
        }
    }
}
