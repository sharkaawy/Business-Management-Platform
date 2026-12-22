using Bmp.Domain.Common;
using Bmp.Domain.Core;

namespace Bmp.Domain.Hr;

public enum LeaveKind
{
    Annual,
    Sick,
    Unpaid,
    Maternity,
    Paternity,
    Marriage,
    Bereavement,
    Hajj,
    Other,
}

public enum LeaveRequestStatus
{
    Pending,
    Approved,
    Rejected,
    Cancelled,
}

/// <summary>HR-11: a kind of leave and how much of it an employee gets each year. 0 days means no balance is kept (unpaid leave).</summary>
public sealed class LeaveType : TenantEntity, IHasRowVersion, IAudited
{
    private LeaveType()
    {
        Code = Name = string.Empty;
    }

    public string Code { get; private set; }

    public string Name { get; private set; }

    public string? NameAr { get; private set; }

    public LeaveKind Kind { get; private set; }

    public decimal DaysPerYear { get; private set; }

    public bool IsPaid { get; private set; }

    /// <summary>Weekends and holidays inside the leave count as leave days (sick, maternity).</summary>
    public bool CountsCalendarDays { get; private set; }

    /// <summary>The most unused days that move to the next year. 0 = none.</summary>
    public decimal CarryOverMax { get; private set; }

    public RecordStatus Status { get; private set; }

    public byte[] RowVersion { get; private set; } = [];

    public bool IsActive => Status == RecordStatus.Active;

    public bool TracksBalance => DaysPerYear > 0m;

    public static Result<LeaveType> Create(string code, string name, string? nameAr, LeaveKind kind, decimal daysPerYear, bool isPaid, bool countsCalendarDays, decimal carryOverMax)
    {
        var type = new LeaveType { Code = (code ?? string.Empty).Trim().ToUpperInvariant(), Kind = kind, Status = RecordStatus.Active };
        var applied = type.Apply(name, nameAr, daysPerYear, isPaid, countsCalendarDays, carryOverMax);
        if (type.Code.Length is 0 or > 30)
        {
            return Error.Validation("HR-11", "Errors.Validation", new Dictionary<string, string[]> { [nameof(Code)] = ["Errors.Required"] });
        }

        return applied.IsFailure ? applied.Error : type;
    }

    public Result Update(string name, string? nameAr, decimal daysPerYear, bool isPaid, bool countsCalendarDays, decimal carryOverMax) =>
        Apply(name, nameAr, daysPerYear, isPaid, countsCalendarDays, carryOverMax);

    public void SetActive(bool active) => Status = active ? RecordStatus.Active : RecordStatus.Inactive;

    private Result Apply(string name, string? nameAr, decimal daysPerYear, bool isPaid, bool countsCalendarDays, decimal carryOverMax)
    {
        var errors = new Dictionary<string, string[]>();
        var cleanName = HrText.Required(name, 100, errors, nameof(Name));
        var cleanNameAr = HrText.Trim(nameAr, 100, errors, nameof(NameAr));
        if (daysPerYear is < 0m or > 366m)
        {
            errors[nameof(DaysPerYear)] = ["Errors.Hr.DaysInvalid"];
        }

        if (carryOverMax < 0m || carryOverMax > daysPerYear)
        {
            errors[nameof(CarryOverMax)] = ["Errors.Hr.DaysInvalid"];
        }

        if (HrText.Fail(errors) is { } error)
        {
            return error;
        }

        Name = cleanName;
        NameAr = cleanNameAr;
        DaysPerYear = daysPerYear;
        IsPaid = isPaid;
        CountsCalendarDays = countsCalendarDays;
        CarryOverMax = carryOverMax;
        return Result.Success();
    }
}

/// <summary>HR-12: the days an employee has of one leave type in one year. Used moves only with an approved request.</summary>
public sealed class LeaveBalance : TenantEntity, IHasRowVersion, IAudited
{
    private LeaveBalance()
    {
    }

    public Guid EmployeeId { get; private set; }

    public Guid LeaveTypeId { get; private set; }

    public int Year { get; private set; }

    public decimal Entitled { get; private set; }

    public decimal CarriedOver { get; private set; }

    public decimal Used { get; private set; }

    public byte[] RowVersion { get; private set; } = [];

    public decimal Remaining => Entitled + CarriedOver - Used;

    public static LeaveBalance Open(Guid employeeId, Guid leaveTypeId, int year, decimal entitled, decimal carriedOver) =>
        new() { EmployeeId = employeeId, LeaveTypeId = leaveTypeId, Year = year, Entitled = entitled, CarriedOver = carriedOver };

    /// <summary>Takes days when a request is approved. Fails when the balance does not cover them.</summary>
    public Result Use(decimal days)
    {
        if (days > Remaining)
        {
            return Error.BusinessRule("HR-12", "Errors.Hr.BalanceTooLow");
        }

        Used += days;
        return Result.Success();
    }

    /// <summary>Gives days back when an approved request is cancelled.</summary>
    public void Restore(decimal days) => Used = Used - days < 0m ? 0m : Used - days;

    /// <summary>HR-12: a manual correction of the year's entitlement and carry over.</summary>
    public Result Adjust(decimal entitled, decimal carriedOver)
    {
        if (entitled < 0m || carriedOver < 0m || entitled + carriedOver < Used)
        {
            return Error.Validation("HR-12", "Errors.Hr.BalanceInvalid");
        }

        Entitled = entitled;
        CarriedOver = carriedOver;
        return Result.Success();
    }
}

/// <summary>HR-13: a request for leave. Days are counted when it is made, from the weekend setting and the public holidays.</summary>
public sealed class LeaveRequest : TenantEntity, IHasRowVersion, IAudited
{
    private LeaveRequest()
    {
    }

    public Guid EmployeeId { get; private set; }

    public Guid LeaveTypeId { get; private set; }

    public DateOnly StartDate { get; private set; }

    public DateOnly EndDate { get; private set; }

    public decimal Days { get; private set; }

    public string? Reason { get; private set; }

    public LeaveRequestStatus Status { get; private set; }

    public Guid? DecidedBy { get; private set; }

    public DateTime? DecidedAtUtc { get; private set; }

    public string? DecisionNote { get; private set; }

    /// <summary>True once an approval has taken days from a balance (so a cancel knows to give them back).</summary>
    public bool BalanceTaken { get; private set; }

    public byte[] RowVersion { get; private set; } = [];

    public static Result<LeaveRequest> Create(Guid employeeId, Guid leaveTypeId, DateOnly start, DateOnly end, decimal days, string? reason)
    {
        var errors = new Dictionary<string, string[]>();
        var request = new LeaveRequest
        {
            EmployeeId = employeeId,
            LeaveTypeId = leaveTypeId,
            StartDate = start,
            EndDate = end,
            Days = days,
            Reason = HrText.Trim(reason, 500, errors, nameof(Reason)),
            Status = LeaveRequestStatus.Pending,
        };
        if (end < start)
        {
            errors[nameof(EndDate)] = ["Errors.Hr.LeaveDatesInvalid"];
        }
        else if (days <= 0m)
        {
            errors[nameof(StartDate)] = ["Errors.Hr.LeaveNoWorkingDays"];
        }

        return HrText.Fail(errors) is { } error ? error : request;
    }

    public bool Overlaps(DateOnly start, DateOnly end) => start <= EndDate && end >= StartDate;

    public Result Approve(Guid userId, DateTime nowUtc, string? note, bool balanceTaken)
    {
        if (Status != LeaveRequestStatus.Pending)
        {
            return Error.BusinessRule("HR-13", "Errors.Hr.LeaveNotPending");
        }

        Status = LeaveRequestStatus.Approved;
        Decide(userId, nowUtc, note);
        BalanceTaken = balanceTaken;
        return Result.Success();
    }

    public Result Reject(Guid userId, DateTime nowUtc, string? note)
    {
        if (Status != LeaveRequestStatus.Pending)
        {
            return Error.BusinessRule("HR-13", "Errors.Hr.LeaveNotPending");
        }

        Status = LeaveRequestStatus.Rejected;
        Decide(userId, nowUtc, note);
        return Result.Success();
    }

    /// <summary>The employee or HR withdraws a request that is waiting or that was approved and has not started.</summary>
    public Result Cancel(Guid userId, DateTime nowUtc, DateOnly today)
    {
        if (Status == LeaveRequestStatus.Pending || (Status == LeaveRequestStatus.Approved && StartDate > today))
        {
            Status = LeaveRequestStatus.Cancelled;
            Decide(userId, nowUtc, null);
            return Result.Success();
        }

        return Error.BusinessRule("HR-13", "Errors.Hr.LeaveCannotCancel");
    }

    public void BalanceReturned() => BalanceTaken = false;

    private void Decide(Guid userId, DateTime nowUtc, string? note)
    {
        DecidedBy = userId;
        DecidedAtUtc = nowUtc;
        DecisionNote = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
    }
}

/// <summary>HR-14: a day nobody works. Leave days and payroll skip it.</summary>
public sealed class PublicHoliday : TenantEntity, IHasRowVersion, IAudited
{
    private PublicHoliday()
    {
        Name = string.Empty;
    }

    public DateOnly Date { get; private set; }

    public string Name { get; private set; }

    public string? NameAr { get; private set; }

    public byte[] RowVersion { get; private set; } = [];

    public static Result<PublicHoliday> Create(DateOnly date, string name, string? nameAr)
    {
        var errors = new Dictionary<string, string[]>();
        var holiday = new PublicHoliday { Date = date, Name = HrText.Required(name, 100, errors, nameof(Name)), NameAr = HrText.Trim(nameAr, 100, errors, nameof(NameAr)) };
        return HrText.Fail(errors) is { } error ? error : holiday;
    }
}

/// <summary>Counts leave days from the weekend and holiday rules (HR-13).</summary>
public static class LeaveCalendar
{
    public static decimal CountDays(DateOnly start, DateOnly end, HrSettings settings, IReadOnlySet<DateOnly> holidays, bool calendarDays)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(holidays);
        if (end < start)
        {
            return 0m;
        }

        var days = 0;
        for (var day = start; day <= end; day = day.AddDays(1))
        {
            if (calendarDays || (!settings.IsWeekend(day) && !holidays.Contains(day)))
            {
                days++;
            }
        }

        return days;
    }
}
