using Bmp.Application.Abstractions;
using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Authorization;
using Bmp.Domain.Common;
using Bmp.Domain.Hr;
using Microsoft.EntityFrameworkCore;

namespace Bmp.Application.Hr;

public sealed record AttendanceEntry(Guid EmployeeId, AttendanceStatus? Status, TimeOnly? CheckIn, TimeOnly? CheckOut, string? Notes);

public sealed record AttendanceDayRow(
    Guid EmployeeId, string Number, string Name, string? NameAr, AttendanceStatus? Status, TimeOnly? CheckIn, TimeOnly? CheckOut, int LateMinutes, int OvertimeMinutes,
    string? Notes, bool OnApprovedLeave);

public sealed record AttendanceDayView(DateOnly Date, bool IsWeekend, string? HolidayName, string? HolidayNameAr, IReadOnlyList<AttendanceDayRow> Rows);

public sealed record GetAttendanceDayQuery(DateOnly Date) : IQuery<Result<AttendanceDayView>>;

public sealed record SaveAttendanceDayCommand(DateOnly Date, IReadOnlyList<AttendanceEntry> Entries) : ICommand<Result<int>>;

public sealed record AttendanceMonthRow(
    Guid EmployeeId, string Number, string Name, string? NameAr, int PresentDays, int AbsentDays, decimal LeaveDays, int LateMinutes, int OvertimeMinutes);

public sealed record GetAttendanceMonthQuery(int Year, int Month) : IQuery<Result<IReadOnlyList<AttendanceMonthRow>>>;

[RequiresPermission(Permissions.Attendance.View)]
[RequiresModule(ModuleCodes.Hr)]
public sealed class GetAttendanceDayHandler(IAppDbContext db) : IHandler<GetAttendanceDayQuery, Result<AttendanceDayView>>
{
    public async Task<Result<AttendanceDayView>> HandleAsync(GetAttendanceDayQuery request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var date = request.Date;
        var settings = await HrSupport.SettingsAsync(db, cancellationToken);
        var holiday = await db.Set<PublicHoliday>().AsNoTracking().SingleOrDefaultAsync(h => h.Date == date, cancellationToken);
        var employees = await db.Set<Employee>().AsNoTracking()
            .Where(e => e.HireDate <= date && (e.TerminationDate == null || e.TerminationDate >= date))
            .OrderBy(e => e.EmployeeNumber).ToListAsync(cancellationToken);
        var records = await db.Set<AttendanceRecord>().AsNoTracking().Where(r => r.Date == date).ToDictionaryAsync(r => r.EmployeeId, cancellationToken);
        var onLeave = (await db.Set<LeaveRequest>().AsNoTracking()
            .Where(r => r.Status == LeaveRequestStatus.Approved && r.StartDate <= date && r.EndDate >= date).Select(r => r.EmployeeId).ToListAsync(cancellationToken)).ToHashSet();

        var rows = employees.Select(e =>
        {
            records.TryGetValue(e.Id, out var r);
            return new AttendanceDayRow(e.Id, e.EmployeeNumber, e.FullName, e.FullNameAr, r?.Status, r?.CheckIn, r?.CheckOut, r?.LateMinutes ?? 0, r?.OvertimeMinutes ?? 0, r?.Notes, onLeave.Contains(e.Id));
        }).ToList();
        return new AttendanceDayView(date, settings.IsWeekend(date), holiday?.Name, holiday?.NameAr, rows);
    }
}

[RequiresPermission(Permissions.Attendance.Manage)]
[RequiresModule(ModuleCodes.Hr)]
public sealed class SaveAttendanceDayHandler(IAppDbContext db, IAuditWriter audit) : IHandler<SaveAttendanceDayCommand, Result<int>>
{
    public async Task<Result<int>> HandleAsync(SaveAttendanceDayCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var date = request.Date;
        var settings = await HrSupport.SettingsAsync(db, cancellationToken);
        var ids = request.Entries.Select(e => e.EmployeeId).Distinct().ToList();
        var employees = await db.Set<Employee>().AsNoTracking().Where(e => ids.Contains(e.Id) && e.HireDate <= date && (e.TerminationDate == null || e.TerminationDate >= date))
            .Select(e => e.Id).ToListAsync(cancellationToken);
        var existing = await db.Set<AttendanceRecord>().Where(r => r.Date == date && ids.Contains(r.EmployeeId)).ToDictionaryAsync(r => r.EmployeeId, cancellationToken);

        var saved = 0;
        foreach (var entry in request.Entries.Where(e => employees.Contains(e.EmployeeId)))
        {
            existing.TryGetValue(entry.EmployeeId, out var record);
            if (entry.Status is not { } status)
            {
                if (record is not null)
                {
                    db.Set<AttendanceRecord>().Remove(record);
                    saved++;
                }

                continue;
            }

            if (record is null)
            {
                var created = AttendanceRecord.Create(entry.EmployeeId, date, status, entry.CheckIn, entry.CheckOut, entry.Notes, settings);
                if (created.IsFailure)
                {
                    db.DiscardChanges();
                    return created.Error;
                }

                db.Set<AttendanceRecord>().Add(created.Value);
            }
            else
            {
                var updated = record.Update(status, entry.CheckIn, entry.CheckOut, entry.Notes, settings);
                if (updated.IsFailure)
                {
                    db.DiscardChanges();
                    return updated.Error;
                }
            }

            saved++;
        }

        audit.Record("Attendance.Saved", nameof(AttendanceRecord), date.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture), newValues: new { saved });
        var result = await HrSupport.SaveAsync(db, cancellationToken);
        return result.IsFailure ? result.Error : saved;
    }
}

[RequiresPermission(Permissions.Attendance.View)]
[RequiresModule(ModuleCodes.Hr)]
public sealed class GetAttendanceMonthHandler(IAppDbContext db) : IHandler<GetAttendanceMonthQuery, Result<IReadOnlyList<AttendanceMonthRow>>>
{
    public async Task<Result<IReadOnlyList<AttendanceMonthRow>>> HandleAsync(GetAttendanceMonthQuery request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Year is < 2000 or > 2100 || request.Month is < 1 or > 12)
        {
            return Error.Validation("HR-15", "Errors.Hr.PeriodInvalid");
        }

        var first = new DateOnly(request.Year, request.Month, 1);
        var last = first.AddMonths(1).AddDays(-1);
        var employees = await db.Set<Employee>().AsNoTracking().Where(e => e.HireDate <= last && (e.TerminationDate == null || e.TerminationDate >= first)).OrderBy(e => e.EmployeeNumber).ToListAsync(cancellationToken);
        var records = await db.Set<AttendanceRecord>().AsNoTracking().Where(r => r.Date >= first && r.Date <= last).ToListAsync(cancellationToken);
        var settings = await HrSupport.SettingsAsync(db, cancellationToken);
        var holidays = await LeaveSupport.HolidaysAsync(db, first, last, cancellationToken);
        var leaves = await db.Set<LeaveRequest>().AsNoTracking().Where(r => r.Status == LeaveRequestStatus.Approved && r.StartDate <= last && r.EndDate >= first).ToListAsync(cancellationToken);
        var types = await db.Set<LeaveType>().AsNoTracking().ToDictionaryAsync(t => t.Id, cancellationToken);

        var rows = employees.Select(e =>
        {
            var mine = records.Where(r => r.EmployeeId == e.Id).ToList();
            var leaveDays = leaves.Where(l => l.EmployeeId == e.Id).Sum(l =>
                LeaveCalendar.CountDays(l.StartDate < first ? first : l.StartDate, l.EndDate > last ? last : l.EndDate, settings, holidays, types.TryGetValue(l.LeaveTypeId, out var t) && t.CountsCalendarDays));
            return new AttendanceMonthRow(
                e.Id, e.EmployeeNumber, e.FullName, e.FullNameAr, mine.Count(r => r.Status == AttendanceStatus.Present), mine.Count(r => r.Status == AttendanceStatus.Absent),
                leaveDays, mine.Sum(r => r.LateMinutes), mine.Sum(r => r.OvertimeMinutes));
        }).ToList();
        return Result.Success<IReadOnlyList<AttendanceMonthRow>>(rows);
    }
}
