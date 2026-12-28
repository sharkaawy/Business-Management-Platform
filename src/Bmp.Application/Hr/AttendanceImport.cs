using System.Globalization;
using Bmp.Application.Abstractions;
using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Authorization;
using Bmp.Domain.Common;
using Bmp.Domain.Hr;
using Microsoft.EntityFrameworkCore;

namespace Bmp.Application.Hr;

/// <summary>One line of an attendance file that could not be used, and why. <c>Reason</c> is a resource key the page translates.</summary>
public sealed record AttendanceImportIssue(int Line, string? EmployeeNumber, string Reason);

/// <summary>Nothing is saved when there is any issue: the file is fixed and sent again. <c>Days</c> is how many dates were written.</summary>
public sealed record AttendanceImportResult(int Saved, int Days, IReadOnlyList<AttendanceImportIssue> Issues);

/// <summary>
/// HR-30: attendance from a file (a fingerprint or door device exports one). Columns: employee number, date (yyyy-MM-dd), check in (HH:mm),
/// check out (HH:mm), status (Present, Absent or OnLeave; optional). A row with times and no status is a day present; a row with only a status
/// is that status. The file is checked completely first and saved only when every line is good.
/// </summary>
public sealed record ImportAttendanceCommand(string Csv) : ICommand<Result<AttendanceImportResult>>;

[RequiresPermission(Permissions.Attendance.Manage)]
[RequiresModule(ModuleCodes.Hr)]
public sealed class ImportAttendanceHandler(
    IAppDbContext db,
    IHandler<SaveAttendanceDayCommand, Result<int>> save,
    IAuditWriter audit) : IHandler<ImportAttendanceCommand, Result<AttendanceImportResult>>
{
    public const int MaxLines = 5000;

    public async Task<Result<AttendanceImportResult>> HandleAsync(ImportAttendanceCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (string.IsNullOrWhiteSpace(request.Csv))
        {
            return Error.Validation("HR-30", "Errors.Hr.ImportEmpty");
        }

        var lines = request.Csv.Split('\n').Select(l => l.Trim('\r', ' ')).ToList();
        if (lines.Count > MaxLines + 1)
        {
            return Error.Validation("HR-30", "Errors.Hr.ImportTooLong");
        }

        var parsed = new List<(int Line, string Number, DateOnly Date, TimeOnly? In, TimeOnly? Out, AttendanceStatus Status)>();
        var issues = new List<AttendanceImportIssue>();
        for (var i = 0; i < lines.Count; i++)
        {
            var raw = lines[i];
            if (raw.Length == 0)
            {
                continue;
            }

            var cells = raw.Split(raw.Contains('\t', StringComparison.Ordinal) ? '\t' : raw.Contains(';', StringComparison.Ordinal) ? ';' : ',').Select(c => c.Trim().Trim('"')).ToArray();
            var number = cells[0].ToUpperInvariant();
            if (cells.Length < 2 || number.Length == 0)
            {
                issues.Add(new(i + 1, number, "Needs at least the employee number and the date"));
                continue;
            }

            if (!DateOnly.TryParseExact(cells[1], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            {
                if (parsed.Count == 0 && issues.Count == 0 && i == FirstLine(lines))
                {
                    continue; // the header row
                }

                issues.Add(new(i + 1, number, "The date must look like 2026-03-15"));
                continue;
            }

            if (!TryTime(cells, 2, out var checkIn) || !TryTime(cells, 3, out var checkOut))
            {
                issues.Add(new(i + 1, number, "A time must look like 08:30"));
                continue;
            }

            AttendanceStatus status;
            var word = cells.Length > 4 ? cells[4] : string.Empty;
            if (word.Length > 0)
            {
                if (!Enum.TryParse(word, true, out status) || !Enum.IsDefined(status))
                {
                    issues.Add(new(i + 1, number, "The status must be Present, Absent or OnLeave"));
                    continue;
                }
            }
            else if (checkIn is not null || checkOut is not null)
            {
                status = AttendanceStatus.Present;
            }
            else
            {
                issues.Add(new(i + 1, number, "Give the check times or a status"));
                continue;
            }

            parsed.Add((i + 1, number, date, checkIn, checkOut, status));
        }

        var numbers = parsed.Select(p => p.Number).Distinct().ToList();
        var employees = await db.Set<Employee>().AsNoTracking().Where(e => numbers.Contains(e.EmployeeNumber))
            .Select(e => new { e.Id, e.EmployeeNumber, e.HireDate, e.TerminationDate }).ToDictionaryAsync(e => e.EmployeeNumber, cancellationToken);
        var seen = new HashSet<(string, DateOnly)>();
        var entries = new Dictionary<DateOnly, List<AttendanceEntry>>();
        foreach (var row in parsed)
        {
            if (!employees.TryGetValue(row.Number, out var employee))
            {
                issues.Add(new(row.Line, row.Number, "No employee has this number"));
            }
            else if (employee.HireDate > row.Date || (employee.TerminationDate is { } end && end < row.Date))
            {
                issues.Add(new(row.Line, row.Number, "The employee was not employed on this date"));
            }
            else if (!seen.Add((row.Number, row.Date)))
            {
                issues.Add(new(row.Line, row.Number, "The same employee and date appear twice"));
            }
            else
            {
                if (!entries.TryGetValue(row.Date, out var day))
                {
                    entries[row.Date] = day = [];
                }

                day.Add(new AttendanceEntry(employee.Id, row.Status, row.In, row.Out, null));
            }
        }

        if (issues.Count > 0)
        {
            return new AttendanceImportResult(0, 0, [.. issues.OrderBy(i => i.Line)]);
        }

        if (entries.Count == 0)
        {
            return Error.Validation("HR-30", "Errors.Hr.ImportEmpty");
        }

        var saved = 0;
        foreach (var (date, day) in entries.OrderBy(e => e.Key))
        {
            var result = await save.HandleAsync(new SaveAttendanceDayCommand(date, day), cancellationToken);
            if (result.IsFailure)
            {
                return result.Error;
            }

            saved += result.Value;
        }

        audit.Record("Attendance.Imported", nameof(AttendanceRecord), null, newValues: new { saved, days = entries.Count });
        return new AttendanceImportResult(saved, entries.Count, []);
    }

    private static int FirstLine(List<string> lines) => lines.FindIndex(l => l.Length > 0);

    private static bool TryTime(string[] cells, int index, out TimeOnly? value)
    {
        value = null;
        if (cells.Length <= index || cells[index].Length == 0)
        {
            return true;
        }

        if (TimeOnly.TryParseExact(cells[index], ["HH:mm", "H:mm", "HH:mm:ss"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var time))
        {
            value = time;
            return true;
        }

        return false;
    }
}
