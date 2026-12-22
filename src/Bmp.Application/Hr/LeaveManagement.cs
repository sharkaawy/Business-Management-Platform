using Bmp.Application.Abstractions;
using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Authorization;
using Bmp.Application.Inventory;
using Bmp.Domain.Common;
using Bmp.Domain.Core;
using Bmp.Domain.Hr;
using Microsoft.EntityFrameworkCore;

namespace Bmp.Application.Hr;

// ---- Leave types (HR-11) ------------------------------------------------------------------------------------------

public sealed record LeaveTypeView(
    Guid Id, string Code, string Name, string? NameAr, LeaveKind Kind, decimal DaysPerYear, bool IsPaid, bool CountsCalendarDays, decimal CarryOverMax, bool IsActive);

public sealed record ListLeaveTypesQuery : IQuery<Result<IReadOnlyList<LeaveTypeView>>>;

public sealed record CreateLeaveTypeCommand(
    string Code, string Name, string? NameAr, LeaveKind Kind, decimal DaysPerYear, bool IsPaid, bool CountsCalendarDays, decimal CarryOverMax) : ICommand<Result<Guid>>;

public sealed record UpdateLeaveTypeCommand(Guid Id, string Name, string? NameAr, decimal DaysPerYear, bool IsPaid, bool CountsCalendarDays, decimal CarryOverMax) : ICommand<Result>;

public sealed record SetLeaveTypeStatusCommand(Guid Id, bool Active) : ICommand<Result>;

// ---- Holidays (HR-14) ---------------------------------------------------------------------------------------------

public sealed record HolidayView(Guid Id, DateOnly Date, string Name, string? NameAr);

public sealed record ListHolidaysQuery(int Year) : IQuery<Result<IReadOnlyList<HolidayView>>>;

public sealed record AddHolidayCommand(DateOnly Date, string Name, string? NameAr) : ICommand<Result<Guid>>;

public sealed record DeleteHolidayCommand(Guid Id) : ICommand<Result>;

// ---- Balances (HR-12) ---------------------------------------------------------------------------------------------

public sealed record LeaveBalanceView(
    Guid EmployeeId, Guid LeaveTypeId, string TypeName, string? TypeNameAr, int Year, decimal Entitled, decimal CarriedOver, decimal Used, decimal Remaining);

public sealed record ListLeaveBalancesQuery(Guid EmployeeId, int Year) : IQuery<Result<IReadOnlyList<LeaveBalanceView>>>;

public sealed record AdjustLeaveBalanceCommand(Guid EmployeeId, Guid LeaveTypeId, int Year, decimal Entitled, decimal CarriedOver) : ICommand<Result>;

// ---- Requests (HR-13) ---------------------------------------------------------------------------------------------

public sealed record LeaveRequestView(
    Guid Id, Guid EmployeeId, string EmployeeNumber, string EmployeeName, string? EmployeeNameAr, Guid LeaveTypeId, string TypeName, string? TypeNameAr, bool IsPaid,
    DateOnly StartDate, DateOnly EndDate, decimal Days, string? Reason, LeaveRequestStatus Status, DateTime? DecidedAtUtc, string? DecisionNote, DateTime CreatedAtUtc);

public sealed record ListLeaveRequestsQuery(LeaveRequestStatus? Status = null, Guid? EmployeeId = null, DateOnly? From = null, DateOnly? To = null)
    : IQuery<Result<IReadOnlyList<LeaveRequestView>>>;

public sealed record CreateLeaveRequestCommand(Guid EmployeeId, Guid LeaveTypeId, DateOnly StartDate, DateOnly EndDate, string? Reason) : ICommand<Result<Guid>>;

public sealed record ApproveLeaveRequestCommand(Guid Id, string? Note) : ICommand<Result>;

public sealed record RejectLeaveRequestCommand(Guid Id, string? Note) : ICommand<Result>;

public sealed record CancelLeaveRequestCommand(Guid Id) : ICommand<Result>;

internal static class LeaveSupport
{
    public static async Task<LeaveBalance> BalanceAsync(IAppDbContext db, Guid employeeId, LeaveType type, int year, CancellationToken cancellationToken)
    {
        var balance = await db.Set<LeaveBalance>().SingleOrDefaultAsync(b => b.EmployeeId == employeeId && b.LeaveTypeId == type.Id && b.Year == year, cancellationToken);
        if (balance is not null)
        {
            return balance;
        }

        var carried = 0m;
        if (type.CarryOverMax > 0m)
        {
            var previous = await db.Set<LeaveBalance>().AsNoTracking().SingleOrDefaultAsync(b => b.EmployeeId == employeeId && b.LeaveTypeId == type.Id && b.Year == year - 1, cancellationToken);
            if (previous is not null && previous.Remaining > 0m)
            {
                carried = Math.Min(previous.Remaining, type.CarryOverMax);
            }
        }

        balance = LeaveBalance.Open(employeeId, type.Id, year, type.DaysPerYear, carried);
        db.Set<LeaveBalance>().Add(balance);
        return balance;
    }

    public static async Task<IReadOnlySet<DateOnly>> HolidaysAsync(IAppDbContext db, DateOnly from, DateOnly to, CancellationToken cancellationToken) =>
        (await db.Set<PublicHoliday>().AsNoTracking().Where(h => h.Date >= from && h.Date <= to).Select(h => h.Date).ToListAsync(cancellationToken)).ToHashSet();

    /// <summary>Builds a pending request: counts the days and refuses overlaps and requests that the balance cannot cover.</summary>
    public static async Task<Result<Guid>> CreateAsync(
        IAppDbContext db, IAuditWriter audit, Guid employeeId, Guid leaveTypeId, DateOnly start, DateOnly end, string? reason, CancellationToken cancellationToken)
    {
        var employee = await db.Set<Employee>().AsNoTracking().SingleOrDefaultAsync(e => e.Id == employeeId, cancellationToken);
        if (employee is null)
        {
            return Error.NotFound("HR-3", "Errors.Hr.EmployeeNotFound");
        }

        if (!employee.IsActive)
        {
            return Error.BusinessRule("HR-13", "Errors.Hr.EmployeeNotActive");
        }

        var type = await db.Set<LeaveType>().AsNoTracking().SingleOrDefaultAsync(t => t.Id == leaveTypeId && t.Status == RecordStatus.Active, cancellationToken);
        if (type is null)
        {
            return Error.NotFound("HR-11", "Errors.Hr.LeaveTypeNotFound");
        }

        if (start < employee.HireDate)
        {
            return Error.Validation("HR-13", "Errors.Hr.LeaveBeforeHire");
        }

        var settings = await HrSupport.SettingsAsync(db, cancellationToken);
        var holidays = await HolidaysAsync(db, start, end, cancellationToken);
        var days = LeaveCalendar.CountDays(start, end, settings, holidays, type.CountsCalendarDays);
        var request = LeaveRequest.Create(employeeId, leaveTypeId, start, end, days, reason);
        if (request.IsFailure)
        {
            return request.Error;
        }

        if (await OverlapsAsync(db, employeeId, start, end, null, cancellationToken))
        {
            return Error.BusinessRule("HR-13", "Errors.Hr.LeaveOverlaps");
        }

        if (type.TracksBalance)
        {
            var balance = await BalanceAsync(db, employeeId, type, start.Year, cancellationToken);
            if (balance.Remaining < days)
            {
                db.DiscardChanges();
                return Error.BusinessRule("HR-12", "Errors.Hr.BalanceTooLow");
            }
        }

        db.Set<LeaveRequest>().Add(request.Value);
        audit.Record("LeaveRequest.Created", nameof(LeaveRequest), request.Value.Id.ToString(), newValues: new { employeeId, leaveTypeId, days });
        var saved = await HrSupport.SaveAsync(db, cancellationToken);
        return saved.IsFailure ? saved.Error : request.Value.Id;
    }

    public static Task<bool> OverlapsAsync(IAppDbContext db, Guid employeeId, DateOnly start, DateOnly end, Guid? except, CancellationToken cancellationToken) =>
        db.Set<LeaveRequest>().AsNoTracking().AnyAsync(
            r => r.EmployeeId == employeeId && r.Id != except && (r.Status == LeaveRequestStatus.Pending || r.Status == LeaveRequestStatus.Approved) && r.StartDate <= end && r.EndDate >= start,
            cancellationToken);

    public static async Task<IReadOnlyList<LeaveRequestView>> ViewsAsync(IAppDbContext db, IQueryable<LeaveRequest> query, CancellationToken cancellationToken)
    {
        var rows = await query.OrderByDescending(r => r.StartDate).ThenByDescending(r => r.CreatedAtUtc).ToListAsync(cancellationToken);
        var employeeIds = rows.Select(r => r.EmployeeId).Distinct().ToList();
        var employees = await db.Set<Employee>().AsNoTracking().Where(e => employeeIds.Contains(e.Id)).ToDictionaryAsync(e => e.Id, cancellationToken);
        var types = await db.Set<LeaveType>().AsNoTracking().ToDictionaryAsync(t => t.Id, cancellationToken);
        return
        [
            .. rows.Select(r =>
            {
                var e = employees.GetValueOrDefault(r.EmployeeId);
                var t = types.GetValueOrDefault(r.LeaveTypeId);
                return new LeaveRequestView(
                    r.Id, r.EmployeeId, e?.EmployeeNumber ?? string.Empty, e?.FullName ?? string.Empty, e?.FullNameAr, r.LeaveTypeId, t?.Name ?? string.Empty, t?.NameAr, t?.IsPaid ?? true,
                    r.StartDate, r.EndDate, r.Days, r.Reason, r.Status, r.DecidedAtUtc, r.DecisionNote, r.CreatedAtUtc);
            }),
        ];
    }

    public static async Task<Result> CancelAsync(
        IAppDbContext db, IAuditWriter audit, ITenantContext tenant, IClock clock, ICurrentUser user, LeaveRequest request, CancellationToken cancellationToken)
    {
        var today = await InventorySupport.TodayAsync(db, tenant, clock, cancellationToken);
        var wasTaken = request.BalanceTaken;
        var cancelled = request.Cancel(user.UserId, clock.UtcNow.UtcDateTime, today);
        if (cancelled.IsFailure)
        {
            return cancelled;
        }

        if (wasTaken)
        {
            var type = await db.Set<LeaveType>().SingleAsync(t => t.Id == request.LeaveTypeId, cancellationToken);
            var balance = await BalanceAsync(db, request.EmployeeId, type, request.StartDate.Year, cancellationToken);
            balance.Restore(request.Days);
            request.BalanceReturned();
        }

        audit.Record("LeaveRequest.Cancelled", nameof(LeaveRequest), request.Id.ToString());
        return await HrSupport.SaveAsync(db, cancellationToken);
    }
}

[RequiresPermission(Permissions.Leaves.View)]
[RequiresModule(ModuleCodes.Hr)]
public sealed class ListLeaveTypesHandler(IAppDbContext db) : IHandler<ListLeaveTypesQuery, Result<IReadOnlyList<LeaveTypeView>>>
{
    public async Task<Result<IReadOnlyList<LeaveTypeView>>> HandleAsync(ListLeaveTypesQuery request, CancellationToken cancellationToken = default)
    {
        var rows = await db.Set<LeaveType>().AsNoTracking().OrderBy(t => t.Kind).ThenBy(t => t.Code).ToListAsync(cancellationToken);
        return Result.Success<IReadOnlyList<LeaveTypeView>>([.. rows.Select(LeaveTypeViews.From)]);
    }
}

internal static class LeaveTypeViews
{
    public static LeaveTypeView From(LeaveType t) => new(t.Id, t.Code, t.Name, t.NameAr, t.Kind, t.DaysPerYear, t.IsPaid, t.CountsCalendarDays, t.CarryOverMax, t.IsActive);
}

[RequiresPermission(Permissions.Leaves.Manage)]
[RequiresModule(ModuleCodes.Hr)]
public sealed class CreateLeaveTypeHandler(IAppDbContext db, IAuditWriter audit) : IHandler<CreateLeaveTypeCommand, Result<Guid>>
{
    public async Task<Result<Guid>> HandleAsync(CreateLeaveTypeCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var type = LeaveType.Create(request.Code, request.Name, request.NameAr, request.Kind, request.DaysPerYear, request.IsPaid, request.CountsCalendarDays, request.CarryOverMax);
        if (type.IsFailure)
        {
            return type.Error;
        }

        var code = type.Value.Code;
        if (await db.Set<LeaveType>().AnyAsync(t => t.Code == code, cancellationToken))
        {
            return Error.Conflict("HR-11", "Errors.Hr.CodeTaken");
        }

        db.Set<LeaveType>().Add(type.Value);
        audit.Record("LeaveType.Created", nameof(LeaveType), type.Value.Id.ToString(), newValues: new { code });
        var saved = await HrSupport.SaveAsync(db, cancellationToken);
        return saved.IsFailure ? saved.Error : type.Value.Id;
    }
}

[RequiresPermission(Permissions.Leaves.Manage)]
[RequiresModule(ModuleCodes.Hr)]
public sealed class UpdateLeaveTypeHandler(IAppDbContext db, IAuditWriter audit) : IHandler<UpdateLeaveTypeCommand, Result>
{
    public async Task<Result> HandleAsync(UpdateLeaveTypeCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var type = await db.Set<LeaveType>().SingleOrDefaultAsync(t => t.Id == request.Id, cancellationToken);
        if (type is null)
        {
            return Error.NotFound("HR-11", "Errors.Hr.LeaveTypeNotFound");
        }

        var updated = type.Update(request.Name, request.NameAr, request.DaysPerYear, request.IsPaid, request.CountsCalendarDays, request.CarryOverMax);
        if (updated.IsFailure)
        {
            return updated;
        }

        audit.Record("LeaveType.Updated", nameof(LeaveType), request.Id.ToString());
        return await HrSupport.SaveAsync(db, cancellationToken);
    }
}

[RequiresPermission(Permissions.Leaves.Manage)]
[RequiresModule(ModuleCodes.Hr)]
public sealed class SetLeaveTypeStatusHandler(IAppDbContext db, IAuditWriter audit) : IHandler<SetLeaveTypeStatusCommand, Result>
{
    public async Task<Result> HandleAsync(SetLeaveTypeStatusCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var type = await db.Set<LeaveType>().SingleOrDefaultAsync(t => t.Id == request.Id, cancellationToken);
        if (type is null)
        {
            return Error.NotFound("HR-11", "Errors.Hr.LeaveTypeNotFound");
        }

        type.SetActive(request.Active);
        audit.Record(request.Active ? "LeaveType.Activated" : "LeaveType.Deactivated", nameof(LeaveType), request.Id.ToString());
        return await HrSupport.SaveAsync(db, cancellationToken);
    }
}

[RequiresPermission(Permissions.Leaves.View)]
[RequiresModule(ModuleCodes.Hr)]
public sealed class ListHolidaysHandler(IAppDbContext db) : IHandler<ListHolidaysQuery, Result<IReadOnlyList<HolidayView>>>
{
    public async Task<Result<IReadOnlyList<HolidayView>>> HandleAsync(ListHolidaysQuery request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var from = new DateOnly(request.Year, 1, 1);
        var to = new DateOnly(request.Year, 12, 31);
        var rows = await db.Set<PublicHoliday>().AsNoTracking().Where(h => h.Date >= from && h.Date <= to).OrderBy(h => h.Date).ToListAsync(cancellationToken);
        return Result.Success<IReadOnlyList<HolidayView>>([.. rows.Select(h => new HolidayView(h.Id, h.Date, h.Name, h.NameAr))]);
    }
}

[RequiresPermission(Permissions.Leaves.Manage)]
[RequiresModule(ModuleCodes.Hr)]
public sealed class AddHolidayHandler(IAppDbContext db, IAuditWriter audit) : IHandler<AddHolidayCommand, Result<Guid>>
{
    public async Task<Result<Guid>> HandleAsync(AddHolidayCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var holiday = PublicHoliday.Create(request.Date, request.Name, request.NameAr);
        if (holiday.IsFailure)
        {
            return holiday.Error;
        }

        var date = request.Date;
        if (await db.Set<PublicHoliday>().AnyAsync(h => h.Date == date, cancellationToken))
        {
            return Error.Conflict("HR-14", "Errors.Hr.HolidayExists");
        }

        db.Set<PublicHoliday>().Add(holiday.Value);
        audit.Record("PublicHoliday.Added", nameof(PublicHoliday), holiday.Value.Id.ToString(), newValues: new { date });
        var saved = await HrSupport.SaveAsync(db, cancellationToken);
        return saved.IsFailure ? saved.Error : holiday.Value.Id;
    }
}

[RequiresPermission(Permissions.Leaves.Manage)]
[RequiresModule(ModuleCodes.Hr)]
public sealed class DeleteHolidayHandler(IAppDbContext db, IAuditWriter audit) : IHandler<DeleteHolidayCommand, Result>
{
    public async Task<Result> HandleAsync(DeleteHolidayCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var holiday = await db.Set<PublicHoliday>().SingleOrDefaultAsync(h => h.Id == request.Id, cancellationToken);
        if (holiday is null)
        {
            return Error.NotFound("HR-14", "Errors.Hr.HolidayNotFound");
        }

        db.Set<PublicHoliday>().Remove(holiday);
        audit.Record("PublicHoliday.Deleted", nameof(PublicHoliday), request.Id.ToString());
        return await HrSupport.SaveAsync(db, cancellationToken);
    }
}

[RequiresPermission(Permissions.Leaves.View)]
[RequiresModule(ModuleCodes.Hr)]
public sealed class ListLeaveBalancesHandler(IAppDbContext db) : IHandler<ListLeaveBalancesQuery, Result<IReadOnlyList<LeaveBalanceView>>>
{
    public async Task<Result<IReadOnlyList<LeaveBalanceView>>> HandleAsync(ListLeaveBalancesQuery request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!await db.Set<Employee>().AnyAsync(e => e.Id == request.EmployeeId, cancellationToken))
        {
            return Error.NotFound("HR-3", "Errors.Hr.EmployeeNotFound");
        }

        return Result.Success(await Balances.ForEmployeeAsync(db, request.EmployeeId, request.Year, cancellationToken));
    }
}

internal static class Balances
{
    /// <summary>One row per active leave type that keeps a balance; a year with no row yet shows the type's default entitlement.</summary>
    public static async Task<IReadOnlyList<LeaveBalanceView>> ForEmployeeAsync(IAppDbContext db, Guid employeeId, int year, CancellationToken cancellationToken)
    {
        var types = await db.Set<LeaveType>().AsNoTracking().Where(t => t.Status == RecordStatus.Active && t.DaysPerYear > 0m).OrderBy(t => t.Kind).ThenBy(t => t.Code).ToListAsync(cancellationToken);
        var rows = await db.Set<LeaveBalance>().AsNoTracking().Where(b => b.EmployeeId == employeeId && b.Year == year).ToDictionaryAsync(b => b.LeaveTypeId, cancellationToken);
        return
        [
            .. types.Select(t => rows.TryGetValue(t.Id, out var b)
                ? new LeaveBalanceView(employeeId, t.Id, t.Name, t.NameAr, year, b.Entitled, b.CarriedOver, b.Used, b.Remaining)
                : new LeaveBalanceView(employeeId, t.Id, t.Name, t.NameAr, year, t.DaysPerYear, 0m, 0m, t.DaysPerYear)),
        ];
    }
}

[RequiresPermission(Permissions.Leaves.Manage)]
[RequiresModule(ModuleCodes.Hr)]
public sealed class AdjustLeaveBalanceHandler(IAppDbContext db, IAuditWriter audit) : IHandler<AdjustLeaveBalanceCommand, Result>
{
    public async Task<Result> HandleAsync(AdjustLeaveBalanceCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!await db.Set<Employee>().AnyAsync(e => e.Id == request.EmployeeId, cancellationToken))
        {
            return Error.NotFound("HR-3", "Errors.Hr.EmployeeNotFound");
        }

        var type = await db.Set<LeaveType>().SingleOrDefaultAsync(t => t.Id == request.LeaveTypeId, cancellationToken);
        if (type is null)
        {
            return Error.NotFound("HR-11", "Errors.Hr.LeaveTypeNotFound");
        }

        var balance = await LeaveSupport.BalanceAsync(db, request.EmployeeId, type, request.Year, cancellationToken);
        var adjusted = balance.Adjust(request.Entitled, request.CarriedOver);
        if (adjusted.IsFailure)
        {
            db.DiscardChanges();
            return adjusted;
        }

        audit.Record("LeaveBalance.Adjusted", nameof(LeaveBalance), balance.Id.ToString(), newValues: new { request.Year, request.Entitled, request.CarriedOver });
        return await HrSupport.SaveAsync(db, cancellationToken);
    }
}

[RequiresPermission(Permissions.Leaves.View)]
[RequiresModule(ModuleCodes.Hr)]
public sealed class ListLeaveRequestsHandler(IAppDbContext db) : IHandler<ListLeaveRequestsQuery, Result<IReadOnlyList<LeaveRequestView>>>
{
    public async Task<Result<IReadOnlyList<LeaveRequestView>>> HandleAsync(ListLeaveRequestsQuery request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var query = db.Set<LeaveRequest>().AsNoTracking().AsQueryable();
        if (request.Status is { } status)
        {
            query = query.Where(r => r.Status == status);
        }

        if (request.EmployeeId is { } employee)
        {
            query = query.Where(r => r.EmployeeId == employee);
        }

        if (request.From is { } from)
        {
            query = query.Where(r => r.EndDate >= from);
        }

        if (request.To is { } to)
        {
            query = query.Where(r => r.StartDate <= to);
        }

        return Result.Success(await LeaveSupport.ViewsAsync(db, query, cancellationToken));
    }
}

[RequiresPermission(Permissions.Leaves.Manage)]
[RequiresModule(ModuleCodes.Hr)]
public sealed class CreateLeaveRequestHandler(IAppDbContext db, IAuditWriter audit) : IHandler<CreateLeaveRequestCommand, Result<Guid>>
{
    public Task<Result<Guid>> HandleAsync(CreateLeaveRequestCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return LeaveSupport.CreateAsync(db, audit, request.EmployeeId, request.LeaveTypeId, request.StartDate, request.EndDate, request.Reason, cancellationToken);
    }
}

[RequiresPermission(Permissions.Leaves.Approve)]
[RequiresModule(ModuleCodes.Hr)]
public sealed class ApproveLeaveRequestHandler(IAppDbContext db, IAuditWriter audit, IClock clock, ICurrentUser user) : IHandler<ApproveLeaveRequestCommand, Result>
{
    public async Task<Result> HandleAsync(ApproveLeaveRequestCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var leave = await db.Set<LeaveRequest>().SingleOrDefaultAsync(r => r.Id == request.Id, cancellationToken);
        if (leave is null)
        {
            return Error.NotFound("HR-13", "Errors.Hr.LeaveNotFound");
        }

        if (leave.Status != LeaveRequestStatus.Pending)
        {
            return Error.BusinessRule("HR-13", "Errors.Hr.LeaveNotPending");
        }

        if (await db.Set<LeaveRequest>().AsNoTracking().AnyAsync(
                r => r.EmployeeId == leave.EmployeeId && r.Id != leave.Id && r.Status == LeaveRequestStatus.Approved && r.StartDate <= leave.EndDate && r.EndDate >= leave.StartDate, cancellationToken))
        {
            return Error.BusinessRule("HR-13", "Errors.Hr.LeaveOverlaps");
        }

        var type = await db.Set<LeaveType>().SingleAsync(t => t.Id == leave.LeaveTypeId, cancellationToken);
        var takesBalance = type.TracksBalance;
        if (takesBalance)
        {
            var balance = await LeaveSupport.BalanceAsync(db, leave.EmployeeId, type, leave.StartDate.Year, cancellationToken);
            var used = balance.Use(leave.Days);
            if (used.IsFailure)
            {
                db.DiscardChanges();
                return used;
            }
        }

        var approved = leave.Approve(user.UserId, clock.UtcNow.UtcDateTime, request.Note, takesBalance);
        if (approved.IsFailure)
        {
            return approved;
        }

        audit.Record("LeaveRequest.Approved", nameof(LeaveRequest), request.Id.ToString(), newValues: new { leave.Days });
        return await HrSupport.SaveAsync(db, cancellationToken);
    }
}

[RequiresPermission(Permissions.Leaves.Approve)]
[RequiresModule(ModuleCodes.Hr)]
public sealed class RejectLeaveRequestHandler(IAppDbContext db, IAuditWriter audit, IClock clock, ICurrentUser user) : IHandler<RejectLeaveRequestCommand, Result>
{
    public async Task<Result> HandleAsync(RejectLeaveRequestCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var leave = await db.Set<LeaveRequest>().SingleOrDefaultAsync(r => r.Id == request.Id, cancellationToken);
        if (leave is null)
        {
            return Error.NotFound("HR-13", "Errors.Hr.LeaveNotFound");
        }

        var rejected = leave.Reject(user.UserId, clock.UtcNow.UtcDateTime, request.Note);
        if (rejected.IsFailure)
        {
            return rejected;
        }

        audit.Record("LeaveRequest.Rejected", nameof(LeaveRequest), request.Id.ToString(), reason: request.Note);
        return await HrSupport.SaveAsync(db, cancellationToken);
    }
}

[RequiresPermission(Permissions.Leaves.Manage)]
[RequiresModule(ModuleCodes.Hr)]
public sealed class CancelLeaveRequestHandler(IAppDbContext db, IAuditWriter audit, ITenantContext tenant, IClock clock, ICurrentUser user) : IHandler<CancelLeaveRequestCommand, Result>
{
    public async Task<Result> HandleAsync(CancelLeaveRequestCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var leave = await db.Set<LeaveRequest>().SingleOrDefaultAsync(r => r.Id == request.Id, cancellationToken);
        return leave is null
            ? Error.NotFound("HR-13", "Errors.Hr.LeaveNotFound")
            : await LeaveSupport.CancelAsync(db, audit, tenant, clock, user, leave, cancellationToken);
    }
}
