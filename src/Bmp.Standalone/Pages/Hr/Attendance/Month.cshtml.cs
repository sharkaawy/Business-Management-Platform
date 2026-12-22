using Bmp.Application.Abstractions;
using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Hr;
using Bmp.Domain.Common;
using Microsoft.AspNetCore.Mvc;

namespace Bmp.Web.Pages.Hr.Attendance;

public sealed class MonthModel(
    IPermissionService permissions,
    IClock clock,
    IHandler<GetAttendanceMonthQuery, Result<IReadOnlyList<AttendanceMonthRow>>> get) : BmpPageModel(permissions)
{
    public IReadOnlyList<AttendanceMonthRow> Rows { get; private set; } = [];

    [BindProperty(SupportsGet = true)]
    public int Year { get; set; }

    [BindProperty(SupportsGet = true)]
    public int Month { get; set; }

    public async Task OnGetAsync()
    {
        await LoadAccessAsync();
        var now = clock.UtcNow;
        if (Year < 2000 || Year > 2100)
        {
            Year = now.Year;
        }

        if (Month is < 1 or > 12)
        {
            Month = now.Month;
        }

        var rows = await get.HandleAsync(new GetAttendanceMonthQuery(Year, Month), Ct);
        Rows = rows.IsSuccess ? rows.Value : [];
        if (rows.IsFailure)
        {
            Show(rows, string.Empty);
        }
    }
}
