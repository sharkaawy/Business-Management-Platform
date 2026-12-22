using Bmp.Domain.Common;

namespace Bmp.Domain.Hr;

public enum AttendanceStatus
{
    Present,
    Absent,
    OnLeave,
}

/// <summary>HR-15: what happened to one employee on one day. Late and overtime minutes are worked out from the check times and the shift setting.</summary>
public sealed class AttendanceRecord : TenantEntity, IHasRowVersion, IAudited
{
    private AttendanceRecord()
    {
    }

    public Guid EmployeeId { get; private set; }

    public DateOnly Date { get; private set; }

    public AttendanceStatus Status { get; private set; }

    public TimeOnly? CheckIn { get; private set; }

    public TimeOnly? CheckOut { get; private set; }

    public int LateMinutes { get; private set; }

    public int OvertimeMinutes { get; private set; }

    public string? Notes { get; private set; }

    public byte[] RowVersion { get; private set; } = [];

    public static Result<AttendanceRecord> Create(Guid employeeId, DateOnly date, AttendanceStatus status, TimeOnly? checkIn, TimeOnly? checkOut, string? notes, HrSettings settings)
    {
        var record = new AttendanceRecord { EmployeeId = employeeId, Date = date };
        var applied = record.Apply(status, checkIn, checkOut, notes, settings);
        return applied.IsFailure ? applied.Error : record;
    }

    public Result Update(AttendanceStatus status, TimeOnly? checkIn, TimeOnly? checkOut, string? notes, HrSettings settings) =>
        Apply(status, checkIn, checkOut, notes, settings);

    private Result Apply(AttendanceStatus status, TimeOnly? checkIn, TimeOnly? checkOut, string? notes, HrSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var errors = new Dictionary<string, string[]>();
        var cleanNotes = HrText.Trim(notes, 250, errors, nameof(Notes));
        if (status == AttendanceStatus.Present && checkIn is { } start && checkOut is { } stop && stop <= start)
        {
            errors[nameof(CheckOut)] = ["Errors.Hr.CheckOutBeforeIn"];
        }

        if (HrText.Fail(errors) is { } error)
        {
            return error;
        }

        Status = status;
        Notes = cleanNotes;
        if (status != AttendanceStatus.Present)
        {
            CheckIn = CheckOut = null;
            LateMinutes = OvertimeMinutes = 0;
            return Result.Success();
        }

        CheckIn = checkIn;
        CheckOut = checkOut;
        LateMinutes = 0;
        OvertimeMinutes = 0;
        if (checkIn is { } arrived)
        {
            var late = (int)(arrived.ToTimeSpan() - settings.ShiftStart.ToTimeSpan()).TotalMinutes;
            LateMinutes = late > settings.LateGraceMinutes ? late : 0;
        }

        if (checkIn is { } from && checkOut is { } to)
        {
            var worked = (int)(to.ToTimeSpan() - from.ToTimeSpan()).TotalMinutes;
            var shift = (int)(settings.ShiftHours * 60m);
            OvertimeMinutes = worked > shift ? worked - shift : 0;
        }

        return Result.Success();
    }
}
