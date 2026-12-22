using Bmp.Application.Abstractions;
using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Authorization;
using Bmp.Application.Hr;
using Bmp.Domain.Common;
using Bmp.Domain.Hr;
using Microsoft.AspNetCore.Mvc;

namespace Bmp.Web.Pages.Hr.Leave;

public sealed class SetupModel(
    IPermissionService permissions,
    IClock clock,
    IHandler<ListLeaveTypesQuery, Result<IReadOnlyList<LeaveTypeView>>> listTypes,
    IHandler<CreateLeaveTypeCommand, Result<Guid>> createType,
    IHandler<UpdateLeaveTypeCommand, Result> updateType,
    IHandler<SetLeaveTypeStatusCommand, Result> typeStatus,
    IHandler<ListHolidaysQuery, Result<IReadOnlyList<HolidayView>>> listHolidays,
    IHandler<AddHolidayCommand, Result<Guid>> addHoliday,
    IHandler<DeleteHolidayCommand, Result> deleteHoliday) : BmpPageModel(permissions)
{
    public IReadOnlyList<LeaveTypeView> Types { get; private set; } = [];

    public IReadOnlyList<HolidayView> Holidays { get; private set; } = [];

    [BindProperty(SupportsGet = true)]
    public int Year { get; set; }

    [BindProperty]
    public Guid TargetId { get; set; }

    [BindProperty]
    public string? Code { get; set; }

    [BindProperty]
    public string? Name { get; set; }

    [BindProperty]
    public string? NameAr { get; set; }

    [BindProperty]
    public LeaveKind Kind { get; set; }

    [BindProperty]
    public decimal DaysPerYear { get; set; }

    [BindProperty]
    public bool IsPaid { get; set; }

    [BindProperty]
    public bool CountsCalendarDays { get; set; }

    [BindProperty]
    public decimal CarryOverMax { get; set; }

    [BindProperty]
    public bool Active { get; set; }

    [BindProperty]
    public DateOnly HolidayDate { get; set; }

    public bool CanManage => Can(Permissions.Leaves.Manage);

    public async Task OnGetAsync() => await LoadAsync();

    public Task<IActionResult> OnPostAddTypeAsync() => ActAsync(async () => Show(
        await createType.HandleAsync(new CreateLeaveTypeCommand(Code ?? "", Name ?? "", NameAr, Kind, DaysPerYear, IsPaid, CountsCalendarDays, CarryOverMax), Ct), "Leave type saved."));

    public Task<IActionResult> OnPostEditTypeAsync() => ActAsync(async () => Show(
        await updateType.HandleAsync(new UpdateLeaveTypeCommand(TargetId, Name ?? "", NameAr, DaysPerYear, IsPaid, CountsCalendarDays, CarryOverMax), Ct), "Leave type saved."));

    public Task<IActionResult> OnPostTypeStatusAsync() => ActAsync(async () => Show(await typeStatus.HandleAsync(new SetLeaveTypeStatusCommand(TargetId, Active), Ct), "Leave type saved."));

    public Task<IActionResult> OnPostAddHolidayAsync() => ActAsync(async () => Show(await addHoliday.HandleAsync(new AddHolidayCommand(HolidayDate, Name ?? "", NameAr), Ct), "Holiday saved."));

    public Task<IActionResult> OnPostDeleteHolidayAsync() => ActAsync(async () => Show(await deleteHoliday.HandleAsync(new DeleteHolidayCommand(TargetId), Ct), "Holiday deleted."));

    private async Task<IActionResult> ActAsync(Func<Task<bool>> action)
    {
        await LoadAccessAsync();
        if (await action())
        {
            ModelState.Clear();
            Code = Name = NameAr = null;
        }

        await LoadAsync();
        return Page();
    }

    private async Task LoadAsync()
    {
        await LoadAccessAsync();
        if (Year < 2000)
        {
            Year = clock.UtcNow.Year;
        }

        var types = await listTypes.HandleAsync(new ListLeaveTypesQuery(), Ct);
        Types = types.IsSuccess ? types.Value : [];
        var holidays = await listHolidays.HandleAsync(new ListHolidaysQuery(Year), Ct);
        Holidays = holidays.IsSuccess ? holidays.Value : [];
    }
}
