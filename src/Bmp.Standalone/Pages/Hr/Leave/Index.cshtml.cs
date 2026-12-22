using Bmp.Application.Abstractions;
using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Authorization;
using Bmp.Application.Hr;
using Bmp.Domain.Common;
using Bmp.Domain.Hr;
using Microsoft.AspNetCore.Mvc;

namespace Bmp.Web.Pages.Hr.Leave;

public sealed class IndexModel(
    IPermissionService permissions,
    IClock clock,
    IHandler<ListLeaveRequestsQuery, Result<IReadOnlyList<LeaveRequestView>>> list,
    IHandler<ListEmployeesQuery, Result<IReadOnlyList<EmployeeListItem>>> listEmployees,
    IHandler<ListLeaveTypesQuery, Result<IReadOnlyList<LeaveTypeView>>> listTypes,
    IHandler<CreateLeaveRequestCommand, Result<Guid>> create,
    IHandler<ApproveLeaveRequestCommand, Result> approve,
    IHandler<RejectLeaveRequestCommand, Result> reject,
    IHandler<CancelLeaveRequestCommand, Result> cancel) : BmpPageModel(permissions)
{
    public IReadOnlyList<LeaveRequestView> Items { get; private set; } = [];

    public IReadOnlyList<EmployeeListItem> Employees { get; private set; } = [];

    public IReadOnlyList<LeaveTypeView> Types { get; private set; } = [];

    public DateOnly Today { get; private set; }

    public bool ShowAll { get; private set; }

    [BindProperty(SupportsGet = true)]
    public LeaveRequestStatus? Status { get; set; } = LeaveRequestStatus.Pending;

    [BindProperty]
    public Guid TargetId { get; set; }

    [BindProperty]
    public string? Note { get; set; }

    [BindProperty]
    public Guid EmployeeId { get; set; }

    [BindProperty]
    public Guid LeaveTypeId { get; set; }

    [BindProperty]
    public DateOnly StartDate { get; set; }

    [BindProperty]
    public DateOnly EndDate { get; set; }

    [BindProperty]
    public string? Reason { get; set; }

    public async Task OnGetAsync()
    {
        ShowAll = Request.Query.ContainsKey("status") && string.IsNullOrEmpty(Request.Query["status"]);
        if (ShowAll)
        {
            Status = null;
        }

        await LoadAsync();
    }

    public Task<IActionResult> OnPostCreateAsync() => ActAsync(async () => Show(
        await create.HandleAsync(new CreateLeaveRequestCommand(EmployeeId, LeaveTypeId, StartDate, EndDate, Reason), Ct), "Leave request saved."));

    public Task<IActionResult> OnPostApproveAsync() => ActAsync(async () => Show(await approve.HandleAsync(new ApproveLeaveRequestCommand(TargetId, Note), Ct), "Leave approved."));

    public Task<IActionResult> OnPostRejectAsync() => ActAsync(async () => Show(await reject.HandleAsync(new RejectLeaveRequestCommand(TargetId, Note), Ct), "Leave rejected."));

    public Task<IActionResult> OnPostCancelAsync() => ActAsync(async () => Show(await cancel.HandleAsync(new CancelLeaveRequestCommand(TargetId), Ct), "Leave cancelled."));

    private async Task<IActionResult> ActAsync(Func<Task<bool>> action)
    {
        await LoadAccessAsync();
        await action();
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

        var items = await list.HandleAsync(new ListLeaveRequestsQuery(Status), Ct);
        Items = items.IsSuccess ? items.Value : [];
        if (Can(Permissions.Leaves.Manage))
        {
            var employees = await listEmployees.HandleAsync(new ListEmployeesQuery(EmployeeStatus.Active), Ct);
            Employees = employees.IsSuccess ? employees.Value : [];
            var types = await listTypes.HandleAsync(new ListLeaveTypesQuery(), Ct);
            Types = types.IsSuccess ? [.. types.Value.Where(t => t.IsActive)] : [];
        }
    }
}
