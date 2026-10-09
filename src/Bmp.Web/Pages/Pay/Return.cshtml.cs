using Bmp.Application.Abstractions;
using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Finance;
using Bmp.Domain.Common;
using Bmp.Domain.Finance;
using Microsoft.AspNetCore.Mvc;

namespace Bmp.Web.Pages.Pay;

/// <summary>
/// Where the provider sends the customer back to (OPY-2). It only reads our own record: the page never marks anything paid. The payment is
/// confirmed by the provider's webhook, or by "Check with the provider", which asks it server to server.
/// </summary>
public sealed class ReturnModel(
    IPermissionService permissions,
    IHandler<GetOnlinePaymentQuery, Result<OnlinePaymentView>> get,
    IHandler<RefreshOnlinePaymentCommand, Result<OnlinePaymentView>> refresh,
    IHandler<RefundOnlinePaymentCommand, Result<OnlineRefundOutcome>> refund) : BmpPageModel(permissions)
{
    public OnlinePaymentView? Payment { get; private set; }

    [BindProperty(SupportsGet = true, Name = "ref")]
    public string? Reference { get; set; }

    [BindProperty]
    public decimal RefundAmount { get; set; }

    [BindProperty]
    public string? RefundReason { get; set; }

    public async Task<IActionResult> OnGetAsync()
    {
        await LoadAsync();
        return Payment is null ? NotFound() : Page();
    }

    public async Task<IActionResult> OnPostRefreshAsync()
    {
        await LoadAsync();
        if (Payment is null)
        {
            return NotFound();
        }

        var result = await refresh.HandleAsync(new RefreshOnlinePaymentCommand(Payment.Id), Ct);
        Show(result, "Checked with the provider.");
        await LoadAsync();
        return Page();
    }

    public async Task<IActionResult> OnPostRefundAsync()
    {
        await LoadAsync();
        if (Payment is null)
        {
            return NotFound();
        }

        var result = await refund.HandleAsync(new RefundOnlinePaymentCommand(Payment.Id, RefundAmount, RefundReason), Ct);
        if (result.IsFailure)
        {
            Show(result, string.Empty);
        }
        else
        {
            Failed = result.Value.Status == OnlineRefundStatus.Failed;
            Message = result.Value.Status switch
            {
                OnlineRefundStatus.Succeeded => "Refunded. The provider confirmed it.",
                OnlineRefundStatus.Requested => "The provider has the refund request. It is recorded here once the provider confirms it.",
                _ => "The provider did not accept the refund. Nothing was changed here.",
            };
        }

        await LoadAsync();
        return Page();
    }

    private async Task LoadAsync()
    {
        await LoadAccessAsync();
        if (string.IsNullOrWhiteSpace(Reference))
        {
            return;
        }

        var result = await get.HandleAsync(new GetOnlinePaymentQuery(Reference), Ct);
        Payment = result.IsSuccess ? result.Value : null;
    }
}
