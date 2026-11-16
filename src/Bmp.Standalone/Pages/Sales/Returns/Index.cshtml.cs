using Bmp.Application.Abstractions;
using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Branches;
using Bmp.Application.Sales;
using Bmp.Domain.Common;
using Bmp.Domain.Core;
using Bmp.Domain.Sales;
using Microsoft.AspNetCore.Mvc;

namespace Bmp.Web.Pages.Sales.Returns;

/// <summary>One line of the return form: how much of an invoice line comes back, in that line's unit, and whether it goes back on the shelf.</summary>
public sealed class SaleReturnInput
{
    public Guid ItemId { get; set; }

    public decimal? Quantity { get; set; }

    public bool Damaged { get; set; }
}

public sealed class IndexModel(
    IPermissionService permissions,
    IHandler<ListSalesReturnsQuery, Result<IReadOnlyList<SalesReturnSummary>>> list,
    IHandler<GetSalesInvoiceQuery, Result<SalesInvoiceView>> getInvoice,
    IHandler<GetSalesReturnableLinesQuery, Result<IReadOnlyList<SalesReturnableLine>>> returnable,
    IHandler<ListWarehousesQuery, Result<IReadOnlyList<WarehouseView>>> listWarehouses,
    IHandler<CreateSalesReturnCommand, Result<Guid>> create) : BmpPageModel(permissions)
{
    public IReadOnlyList<SalesReturnSummary> Items { get; private set; } = [];

    public SalesInvoiceView? Invoice { get; private set; }

    public IReadOnlyList<SalesReturnableLine> Lines { get; private set; } = [];

    public IReadOnlyList<WarehouseView> Warehouses { get; private set; } = [];

    [BindProperty(SupportsGet = true)]
    public SalesReturnStatus? Status { get; set; }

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
    public List<SaleReturnInput> Inputs { get; set; } = [];

    public Task OnGetAsync() => LoadAsync(prefill: true);

    public async Task<IActionResult> OnPostCreateAsync()
    {
        await LoadAccessAsync();
        var lines = Inputs.Where(i => i.Quantity is > 0).Select(i => new SalesReturnLine(i.ItemId, i.Quantity!.Value, !i.Damaged, null)).ToList();
        var created = await create.HandleAsync(new CreateSalesReturnCommand(InvoiceId ?? Guid.Empty, WarehouseId, ReturnDate, Reason, lines), Ct);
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
        var items = await list.HandleAsync(new ListSalesReturnsQuery(Status), Ct);
        Items = items.IsSuccess ? items.Value : [];

        if (InvoiceId is { } id)
        {
            var invoice = await getInvoice.HandleAsync(new GetSalesInvoiceQuery(id), Ct);
            Invoice = invoice.IsSuccess ? invoice.Value : null;
            var lines = await returnable.HandleAsync(new GetSalesReturnableLinesQuery(id), Ct);
            Lines = lines.IsSuccess ? lines.Value : [];
            var warehouses = await listWarehouses.HandleAsync(new ListWarehousesQuery(), Ct);
            Warehouses = warehouses.IsSuccess ? [.. warehouses.Value.Where(w => w.Status == RecordStatus.Active)] : [];
            if (prefill)
            {
                WarehouseId = Invoice?.WarehouseId;
            }

            Inputs = [.. Lines.Select(l => new SaleReturnInput
            {
                ItemId = l.ItemId,
                Quantity = Inputs.FirstOrDefault(i => i.ItemId == l.ItemId)?.Quantity,
                Damaged = Inputs.FirstOrDefault(i => i.ItemId == l.ItemId)?.Damaged ?? false,
            })];
        }
    }
}
