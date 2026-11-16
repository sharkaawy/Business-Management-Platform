using Bmp.Application.Abstractions;
using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Finance;
using Bmp.Application.Purchasing;
using Bmp.Application.Sales;
using Bmp.Domain.Common;
using Bmp.Domain.Finance;
using Bmp.Domain.Purchasing;
using Bmp.Domain.Sales;
using Microsoft.AspNetCore.Mvc;

namespace Bmp.Web.Pages.Finance.Payments;

public sealed class DetailsModel(
    IPermissionService permissions,
    IHandler<GetPaymentQuery, Result<PaymentView>> get,
    IHandler<ListSalesInvoicesQuery, Result<IReadOnlyList<SalesInvoiceSummary>>> listSales,
    IHandler<ListPurchaseInvoicesQuery, Result<IReadOnlyList<PurchaseInvoiceSummary>>> listPurchases,
    IHandler<AllocatePaymentCommand, Result> allocate,
    IHandler<ClearChequeCommand, Result> clear,
    IHandler<ListFinancialAccountsQuery, Result<IReadOnlyList<FinancialAccountSummary>>> listAccounts,
    IHandler<RefundPaymentCommand, Result<Guid>> refund,
    IHandler<VoidPaymentCommand, Result> voidPayment) : BmpPageModel(permissions)
{
    public PaymentView? Payment { get; private set; }

    /// <summary>Open invoices of the payment's party that it could settle.</summary>
    public IReadOnlyList<OpenInvoice> OpenInvoices { get; private set; } = [];

    [BindProperty(SupportsGet = true)]
    public Guid Id { get; set; }

    [BindProperty]
    public Guid InvoiceId { get; set; }

    [BindProperty]
    public decimal AllocateAmount { get; set; }

    public IReadOnlyList<FinancialAccountSummary> Accounts { get; private set; } = [];

    [BindProperty]
    public decimal RefundAmount { get; set; }

    [BindProperty]
    public string? ReversalReason { get; set; }

    [BindProperty]
    public Guid RefundAccountId { get; set; }

    [BindProperty]
    public PaymentMethodKind RefundMethod { get; set; }

    public sealed record OpenInvoice(Guid Id, string Label, decimal Balance);

    public async Task<IActionResult> OnGetAsync()
    {
        await LoadAsync();
        return Payment is null ? NotFound() : Page();
    }

    public async Task<IActionResult> OnPostAllocateAsync()
    {
        await LoadAccessAsync();
        return await ActAsync(await allocate.HandleAsync(new AllocatePaymentCommand(Id, InvoiceId, AllocateAmount), Ct), "Payment allocated.");
    }

    public async Task<IActionResult> OnPostClearAsync(bool cleared)
    {
        await LoadAccessAsync();
        return await ActAsync(await clear.HandleAsync(new ClearChequeCommand(Id, cleared, null), Ct), cleared ? "Cheque cleared." : "Cheque marked as bounced.");
    }

    public async Task<IActionResult> OnPostRefundAsync()
    {
        await LoadAccessAsync();
        var result = await refund.HandleAsync(new RefundPaymentCommand(Id, RefundAmount, ReversalReason, RefundAccountId, RefundMethod, null), Ct);
        if (result.IsSuccess)
        {
            return RedirectToPage("Details", new { id = result.Value });
        }

        return await ActAsync(result, string.Empty);
    }

    public async Task<IActionResult> OnPostVoidAsync()
    {
        await LoadAccessAsync();
        return await ActAsync(await voidPayment.HandleAsync(new VoidPaymentCommand(Id, ReversalReason), Ct), "Payment voided.");
    }

    private async Task<IActionResult> ActAsync(Result result, string success)
    {
        Show(result, success);
        await LoadAsync();
        return Payment is null ? NotFound() : Page();
    }

    private async Task LoadAsync()
    {
        await LoadAccessAsync();
        var result = await get.HandleAsync(new GetPaymentQuery(Id), Ct);
        Payment = result.IsSuccess ? result.Value : null;
        var accounts = await listAccounts.HandleAsync(new ListFinancialAccountsQuery(ActiveOnly: true), Ct);
        Accounts = accounts.IsSuccess ? accounts.Value : [];
        if (Payment is not { } p || p.Unallocated <= 0 || p.Status is not (PaymentStatus.Successful or PaymentStatus.PartiallyRefunded))
        {
            return;
        }

        if (p.PartyType == PaymentPartyType.Customer && p.PaymentType == PaymentType.Receipt)
        {
            var invoices = await listSales.HandleAsync(new ListSalesInvoicesQuery(null, p.PartyId), Ct);
            OpenInvoices = invoices.IsSuccess
                ? [.. invoices.Value.Where(i => i.Status.IsOpen() && i.Balance > 0).Select(i => new OpenInvoice(i.Id, $"{i.DisplayNumber} ({i.InvoiceDate:yyyy-MM-dd})", i.Balance!.Value))]
                : [];
        }
        else if (p.PartyType == PaymentPartyType.Supplier)
        {
            var invoices = await listPurchases.HandleAsync(new ListPurchaseInvoicesQuery(PurchaseInvoiceStatus.Posted, p.PartyId), Ct);
            OpenInvoices = invoices.IsSuccess
                ? [.. invoices.Value.Where(i => i.Balance > 0).Select(i => new OpenInvoice(i.Id, $"{i.DisplayNumber} / {i.SupplierInvoiceNumber}", i.Balance!.Value))]
                : [];
        }
    }
}
