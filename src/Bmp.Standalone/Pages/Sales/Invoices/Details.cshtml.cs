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

public sealed class DetailsModel(
    IPermissionService permissions,
    IHandler<GetSalesInvoiceQuery, Result<SalesInvoiceView>> get,
    IHandler<ListWarehousesQuery, Result<IReadOnlyList<WarehouseView>>> listWarehouses,
    IHandler<ListProductsQuery, Result<IReadOnlyList<ProductView>>> listProducts,
    IHandler<ListTaxesQuery, Result<IReadOnlyList<TaxView>>> listTaxes,
    IHandler<ListExemptionReasonsQuery, Result<IReadOnlyList<ExemptionReasonView>>> listReasons,
    IHandler<ReviseSalesInvoiceCommand, Result> revise,
    IHandler<IssueSalesInvoiceCommand, Result> issue,
    IHandler<CancelSalesInvoiceCommand, Result> cancel,
    IHandler<UpdateSalesInvoiceNotesCommand, Result> updateNotes,
    IHandler<IssuePriceAdjustmentCommand, Result<Guid>> adjust,
    IHandler<ApplyCustomerCreditCommand, Result> applyCredit,
    IHandler<GetCustomerCreditQuery, Result<CustomerCreditView>> getCredit,
    IHandler<ListCreditNotesQuery, Result<IReadOnlyList<CreditNoteSummary>>> listNotes,
    IHandler<DeleteSalesInvoiceCommand, Result> delete,
    IHandler<Bmp.Application.Finance.InitiateOnlinePaymentCommand, Result<Bmp.Application.Finance.InitiatedOnlinePayment>> payOnline) : BmpPageModel(permissions)
{
    public SalesInvoiceView? Invoice { get; private set; }

    public IReadOnlyList<CreditNoteSummary> CreditNotes { get; private set; } = [];

    /// <summary>What the customer has on credit, shown when it could settle this invoice.</summary>
    public decimal CustomerCredit { get; private set; }

    [BindProperty]
    public Guid AdjustItemId { get; set; }

    [BindProperty]
    public decimal? AdjustAmount { get; set; }

    [BindProperty]
    public string? AdjustReason { get; set; }

    [BindProperty]
    public decimal? CreditAmount { get; set; }

    public IReadOnlyList<WarehouseView> Warehouses { get; private set; } = [];

    public IReadOnlyList<LineOption> Options { get; private set; } = [];

    public IReadOnlyList<TaxOption> Taxes { get; private set; } = [];

    /// <summary>TAX-3: the active exemption reasons, for lines whose tax is exempt.</summary>
    public IReadOnlyList<TaxOption> Reasons { get; private set; } = [];

    [BindProperty(SupportsGet = true)]
    public Guid Id { get; set; }

    [BindProperty]
    public DateOnly InvoiceDate { get; set; }

    [BindProperty]
    public DateOnly DueDate { get; set; }

    [BindProperty]
    public Guid? WarehouseId { get; set; }

    [BindProperty]
    public string? Notes { get; set; }

    [BindProperty]
    public string? Reason { get; set; }

    [BindProperty]
    public List<SaleLineForm> Lines { get; set; } = [];

    public async Task<IActionResult> OnGetAsync()
    {
        await LoadAsync(prefill: true);
        return Invoice is null ? NotFound() : Page();
    }

    public async Task<IActionResult> OnPostReviseAsync()
    {
        await LoadAccessAsync();
        var lines = SaleLineForm.ToLines(Lines);
        var result = lines.IsFailure
            ? (Result)lines.Error
            : await revise.HandleAsync(new ReviseSalesInvoiceCommand(Id, InvoiceDate, DueDate, WarehouseId, Notes, lines.Value), Ct);
        return await ActAsync(result, "Draft saved.", keepForm: true);
    }

    public async Task<IActionResult> OnPostIssueAsync()
    {
        await LoadAccessAsync();
        return await ActAsync(await issue.HandleAsync(new IssueSalesInvoiceCommand(Id), Ct), "Issued: the invoice is numbered and the stock taken out.");
    }

    public async Task<IActionResult> OnPostCancelAsync()
    {
        await LoadAccessAsync();
        return await ActAsync(await cancel.HandleAsync(new CancelSalesInvoiceCommand(Id, Reason), Ct), "Cancelled: the number is kept and the stock went back.");
    }

    public async Task<IActionResult> OnPostNotesAsync()
    {
        await LoadAccessAsync();
        return await ActAsync(await updateNotes.HandleAsync(new UpdateSalesInvoiceNotesCommand(Id, Notes), Ct), "Notes saved.");
    }

    public async Task<IActionResult> OnPostAdjustAsync()
    {
        await LoadAccessAsync();
        var created = await adjust.HandleAsync(new IssuePriceAdjustmentCommand(Id, AdjustItemId, AdjustAmount ?? 0m, AdjustReason, null), Ct);
        if (Show(created, "Credit note issued."))
        {
            return RedirectToPage("/Sales/CreditNotes/Details", new { id = created.Value });
        }

        await LoadAsync(prefill: true);
        return Invoice is null ? NotFound() : Page();
    }

    public async Task<IActionResult> OnPostApplyCreditAsync() =>
        await ActAsync(await applyCredit.HandleAsync(new ApplyCustomerCreditCommand(Id, CreditAmount ?? 0m), Ct), "Customer credit applied.");

    /// <summary>OPY-2: starts a checkout for what the invoice still owes and sends the customer to the provider. Nothing is marked paid here.</summary>
    public async Task<IActionResult> OnPostPayOnlineAsync()
    {
        await LoadAccessAsync();
        var back = new Uri(Url.PageLink("/Pay/Return")!);
        var result = await payOnline.HandleAsync(new Bmp.Application.Finance.InitiateOnlinePaymentCommand(Id, "THAWANI", back, back), Ct);
        if (result.IsSuccess)
        {
            return Redirect(result.Value.RedirectUrl.ToString());
        }

        return await ActAsync(result, string.Empty);
    }

    public async Task<IActionResult> OnPostDeleteAsync()
    {
        await LoadAccessAsync();
        var result = await delete.HandleAsync(new DeleteSalesInvoiceCommand(Id), Ct);
        if (result.IsSuccess)
        {
            return RedirectToPage("Index");
        }

        return await ActAsync(result, string.Empty);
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
        var result = await get.HandleAsync(new GetSalesInvoiceQuery(Id), Ct);
        Invoice = result.IsSuccess ? result.Value : null;
        var warehouses = await listWarehouses.HandleAsync(new ListWarehousesQuery(), Ct);
        Warehouses = warehouses.IsSuccess ? [.. warehouses.Value.Where(w => w.Status == RecordStatus.Active)] : [];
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

        if (Invoice is null)
        {
            return;
        }

        if (Invoice.Status.IsLive() && Can(Permissions.CreditNotes.View))
        {
            var notes = await listNotes.HandleAsync(new ListCreditNotesQuery(null, Id), Ct);
            CreditNotes = notes.IsSuccess ? notes.Value : [];
            var credit = await getCredit.HandleAsync(new GetCustomerCreditQuery(Invoice.CustomerId), Ct);
            CustomerCredit = credit.IsSuccess ? credit.Value.Balance : 0m;
        }

        if (prefill)
        {
            (InvoiceDate, DueDate, WarehouseId, Notes) = (Invoice.InvoiceDate, Invoice.DueDate, Invoice.WarehouseId, Invoice.Notes);
        }

        if (Invoice.Status == SalesInvoiceStatus.Draft)
        {
            Lines = prefill
                ? SaleLineForm.Pad(Invoice.Lines.Select(l => new SaleLineForm
                {
                    Option = l.ProductId is { } p && l.UnitId is { } u ? LineForm.Join(p, u) : null,
                    Description = l.ProductId is null ? l.Description : null,
                    Quantity = l.Quantity,
                    Price = l.UnitPrice,
                    Discount = l.DiscountAmount == 0 ? null : l.DiscountAmount,
                    TaxId = l.TaxId,
                    ExemptionReasonId = l.TaxExemptionReasonId,
                }), 6)
                : SaleLineForm.Pad(Lines, 6);
        }
    }
}
