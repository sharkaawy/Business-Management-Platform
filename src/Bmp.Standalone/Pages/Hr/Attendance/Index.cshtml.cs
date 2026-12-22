using Bmp.Application.Abstractions;
using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Authorization;
using Bmp.Application.Hr;
using Bmp.Domain.Common;
using Bmp.Domain.Hr;
using Microsoft.AspNetCore.Mvc;

namespace Bmp.Web.Pages.Hr.Attendance;

/// <summary>One day for everybody: pick the date, mark each employee present, absent or on leave, with the times.</summary>
public sealed class IndexModel(
    IPermissionService permissions,
    IClock clock,
    IHandler<GetAttendanceDayQuery, Result<AttendanceDayView>> get,
    IHandler<SaveAttendanceDayCommand, Result<int>> save) : BmpPageModel(permissions)
{
    public AttendanceDayView? Day { get; private set; }

    [BindProperty(SupportsGet = true)]
    public DateOnly? Date { get; set; }

    /// <summary>The sheet as posted: one row per employee, in step with <see cref="Ids"/>.</summary>
    [BindProperty]
    public List<Guid> Ids { get; set; } = [];

    [BindProperty]
    public List<string?> Statuses { get; set; } = [];

    [BindProperty]
    public List<string?> CheckIns { get; set; } = [];

    [BindProperty]
    public List<string?> CheckOuts { get; set; } = [];

    [BindProperty]
    public List<string?> Notes { get; set; } = [];

    public bool CanManage => Can(Permissions.Attendance.Manage);

    public async Task OnGetAsync() => await LoadAsync();

    public async Task<IActionResult> OnPostAsync()
    {
        await LoadAccessAsync();
        var entries = new List<AttendanceEntry>();
        for (var i = 0; i < Ids.Count; i++)
        {
            AttendanceStatus? status = Enum.TryParse<AttendanceStatus>(At(Statuses, i), out var s) ? s : null;
            entries.Add(new AttendanceEntry(Ids[i], status, Time(At(CheckIns, i)), Time(At(CheckOuts, i)), At(Notes, i)));
        }

        var result = await save.HandleAsync(new SaveAttendanceDayCommand(Date ?? Today, entries), Ct);
        Show(result, "Attendance saved.");
        await LoadAsync();
        return Page();
    }

    private DateOnly Today => DateOnly.FromDateTime(clock.UtcNow.UtcDateTime);

    private static string? At(List<string?> list, int index) => index < list.Count ? list[index] : null;

    private static TimeOnly? Time(string? text) => TimeOnly.TryParse(text, out var t) ? t : null;

    private async Task LoadAsync()
    {
        await LoadAccessAsync();
        Date ??= Today;
        var day = await get.HandleAsync(new GetAttendanceDayQuery(Date.Value), Ct);
        Day = day.IsSuccess ? day.Value : null;
        if (day.IsFailure)
        {
            Show(day, string.Empty);
        }
    }
}
