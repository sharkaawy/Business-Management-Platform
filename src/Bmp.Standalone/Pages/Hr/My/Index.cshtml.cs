using Bmp.Application.Abstractions;
using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Hr;
using Bmp.Domain.Common;
using Bmp.Domain.Hr;
using Microsoft.AspNetCore.Mvc;

namespace Bmp.Web.Pages.Hr.My;

/// <summary>An employee's own page: balances, leave requests and payslips. Any signed-in member whose account is linked to an employee file can open it.</summary>
public sealed class IndexModel(
    IPermissionService permissions,
    IClock clock,
    IHandler<GetMyHrQuery, Result<MyHrView>> get,
    IHandler<ListMyLeaveRequestsQuery, Result<IReadOnlyList<LeaveRequestView>>> listRequests,
    IHandler<RequestMyLeaveCommand, Result<Guid>> request,
    IHandler<CancelMyLeaveCommand, Result> cancel,
    IHandler<ListMyPayslipsQuery, Result<IReadOnlyList<MyPayslipItem>>> listPayslips) : BmpPageModel(permissions)
{
    public MyHrView? Me { get; private set; }

    public IReadOnlyList<LeaveRequestView> Requests { get; private set; } = [];

    public IReadOnlyList<MyPayslipItem> Payslips { get; private set; } = [];

    public DateOnly Today { get; private set; }

    [BindProperty]
    public Guid LeaveTypeId { get; set; }

    [BindProperty]
    public DateOnly StartDate { get; set; }

    [BindProperty]
    public DateOnly EndDate { get; set; }

    [BindProperty]
    public string? Reason { get; set; }

    [BindProperty]
    public Guid TargetId { get; set; }

    public async Task OnGetAsync() => await LoadAsync();

    public async Task<IActionResult> OnPostRequestAsync()
    {
        await LoadAccessAsync();
        var ok = Show(await request.HandleAsync(new RequestMyLeaveCommand(LeaveTypeId, StartDate, EndDate, Reason), Ct), "Your leave request was sent for approval.");
        if (ok)
        {
            ModelState.Clear();
            Reason = null;
        }

        await LoadAsync();
        return Page();
    }

    public async Task<IActionResult> OnPostCancelAsync()
    {
        await LoadAccessAsync();
        Show(await cancel.HandleAsync(new CancelMyLeaveCommand(TargetId), Ct), "Leave cancelled.");
        await LoadAsync();
        return Page();
    }

    private async Task LoadAsync()
    {
        await LoadAccessAsync();
        Today = DateOnly.FromDateTime(clock.UtcNow.UtcDateTime);
        if (StartDate == default)
        {
            StartDate = EndDate = Today;
        }

        var me = await get.HandleAsync(new GetMyHrQuery(), Ct);
        Me = me.IsSuccess ? me.Value : null;
        if (me.IsFailure)
        {
            Show(me, string.Empty);
            return;
        }

        var requests = await listRequests.HandleAsync(new ListMyLeaveRequestsQuery(), Ct);
        Requests = requests.IsSuccess ? requests.Value : [];
        var payslips = await listPayslips.HandleAsync(new ListMyPayslipsQuery(), Ct);
        Payslips = payslips.IsSuccess ? payslips.Value : [];
    }
}
