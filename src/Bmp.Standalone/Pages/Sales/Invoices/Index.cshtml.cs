using Bmp.Application.Abstractions;
using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Authorization;
using Bmp.Application.Branches;
using Bmp.Application.Catalog;
using Bmp.Application.Sales;
using Bmp.Domain.Common;
using Bmp.Domain.Core;
using Bmp.Domain.Sales;
using Bmp.Web.Pages.Shared;
using Microsoft.AspNetCore.Mvc;

namespace Bmp.Web.Pages.Sales.Invoices;

public sealed class IndexModel(
    IPermissionService permissions,
    IHandler<ListSalesInvoicesQuery, Result<IReadOnlyList<SalesInvoiceSummary>>> list,
    IHandler<ListBranchesQuery, Result<IReadOnlyList<BranchView>>> listBranches,
    IHandler<ListWarehousesQuery, Result<IReadOnlyList<WarehouseView>>> listWarehouses,
    IHandler<ListCustomersQuery, Result<IReadOnlyList<CustomerView>>> listCustomers,
    IHandler<ListProductsQuery, Result<IReadOnlyList<ProductView>>> listProducts,
    IHandler<ListTaxesQuery, Result<IReadOnlyList<TaxView>>> listTaxes,
    IHandler<ListExemptionReasonsQuery, Result<IReadOnlyList<ExemptionReasonView>>> listReasons,
    IHandler<CreateSalesInvoiceCommand, Result<Guid>> create) : BmpPageModel(permissions)
{
    public IReadOnlyList<SalesInvoiceSummary> Items { get; private set; } = [];

    public IReadOnlyList<BranchView> Branches { get; private set; } = [];

    public IReadOnlyList<WarehouseView> Warehouses { get; private set; } = [];

    public IReadOnlyList<CustomerView> Customers { get; private set; } = [];

    public IReadOnlyList<LineOption> Options { get; private set; } = [];

    public IReadOnlyList<TaxOption> Taxes { get; private set; } = [];

    /// <summary>TAX-3: the active exemption reasons, for lines whose tax is exempt.</summary>
    public IReadOnlyList<TaxOption> Reasons { get; private set; } = [];

    [BindProperty(SupportsGet = true)]
    public SalesInvoiceStatus? Status { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? Search { get; set; }

    [BindProperty]
    public Guid BranchId { get; set; }

    [BindProperty]
    public Guid CustomerId { get; set; }

    [BindProperty]
    public DateOnly? InvoiceDate { get; set; }

    [BindProperty]
    public DateOnly? DueDate { get; set; }

    [BindProperty]
    public Guid? WarehouseId { get; set; }

    [BindProperty]
    public string? Notes { get; set; }

    [BindProperty]
    public List<SaleLineForm> Lines { get; set; } = [];

    public async Task OnGetAsync()
    {
        await LoadAsync();
        Lines = SaleLineForm.Pad(Lines, 6);
    }

    public async Task<IActionResult> OnPostCreateAsync()
    {
        await LoadAccessAsync();
        var lines = SaleLineForm.ToLines(Lines);
        if (lines.IsFailure)
        {
            Show(lines, string.Empty);
        }
        else
        {
            var created = await create.HandleAsync(
                new CreateSalesInvoiceCommand(BranchId, CustomerId, InvoiceDate, DueDate, WarehouseId, Notes, lines.Value), Ct);
            if (Show(created, "Invoice saved as a draft."))
            {
                return RedirectToPage("Details", new { id = created.Value });
            }
        }

        await LoadAsync();
        Lines = SaleLineForm.Pad(Lines, 6);
        return Page();
    }

    private async Task LoadAsync()
    {
        await LoadAccessAsync();
        var items = await list.HandleAsync(new ListSalesInvoicesQuery(Status, null, Search), Ct);
        Items = items.IsSuccess ? items.Value : [];
        var branches = await listBranches.HandleAsync(new ListBranchesQuery(), Ct);
        Branches = branches.IsSuccess ? [.. branches.Value.Where(b => b.Status == RecordStatus.Active)] : [];
        var warehouses = await listWarehouses.HandleAsync(new ListWarehousesQuery(), Ct);
        Warehouses = warehouses.IsSuccess ? [.. warehouses.Value.Where(w => w.Status == RecordStatus.Active)] : [];
        var customers = await listCustomers.HandleAsync(new ListCustomersQuery(), Ct);
        Customers = customers.IsSuccess ? [.. customers.Value.Where(c => c.Status == RecordStatus.Active)] : [];
        var products = await listProducts.HandleAsync(new ListProductsQuery(), Ct);
        Options = products.IsSuccess ? LineOptions.From(products.Value, trackedOnly: false) : [];
        if (Can(Permissions.Taxes.View))
        {
            var taxes = await listTaxes.HandleAsync(new ListTaxesQuery(), Ct);
            Taxes = taxes.IsSuccess
                ? [.. taxes.Value.Where(t => t.Status == RecordStatus.Active).Select(t => new TaxOption(t.Id, t.CurrentRate is null ? t.Code : $"{t.Code} ({t.CurrentRate:0.####}%)"))]
                : [];
            var reasons = await listReasons.HandleAsync(new ListExemptionReasonsQuery(), Ct);
            Reasons = reasons.IsSuccess
                ? [.. reasons.Value.Where(r => r.Status == RecordStatus.Active).Select(r => new TaxOption(r.Id, r.Text))]
                : [];
        }

        if (BranchId == Guid.Empty && Branches.Count > 0)
        {
            BranchId = Branches.FirstOrDefault(b => b.IsMain)?.Id ?? Branches[0].Id;
        }
    }
}
