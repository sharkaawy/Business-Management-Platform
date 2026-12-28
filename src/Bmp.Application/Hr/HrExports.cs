using System.Globalization;
using System.Text;
using Bmp.Application.Abstractions;
using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Authorization;
using Bmp.Application.Reports;
using Bmp.Domain.Common;
using Bmp.Domain.Hr;
using Bmp.Domain.Platform;
using Microsoft.EntityFrameworkCore;

namespace Bmp.Application.Hr;

/// <summary>The files made from an approved payroll run.</summary>
public enum PayrollFile
{
    /// <summary>The salary transfer list for the bank (CSV): who is paid how much, into which account.</summary>
    BankTransfer,

    /// <summary>The monthly social insurance (PASI) statement: insurable salary and the two shares, per employee.</summary>
    Pasi,

    /// <summary>The whole payroll as one sheet, for the accountant.</summary>
    Register,
}

/// <summary>
/// HR-29: the files an accountant hands to the bank and to the insurance fund. They are made from an approved or paid run only, never from a draft,
/// and every export is written to the audit trail. The column layout is a general one; a bank that asks for its own layout needs the file
/// reshaped by the accountant (the amounts and accounts are all in it).
/// </summary>
public sealed record ExportPayrollFileQuery(Guid RunId, PayrollFile File) : IQuery<Result<ReportFile>>;

[RequiresPermission(Permissions.Payroll.View)]
[RequiresModule(ModuleCodes.Hr)]
public sealed class ExportPayrollFileHandler(IAppDbContext db, IReportExporter exporter, IAuditWriter audit) : IHandler<ExportPayrollFileQuery, Result<ReportFile>>
{
    private const string CsvType = "text/csv; charset=utf-8";
    private const string ExcelType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    public async Task<Result<ReportFile>> HandleAsync(ExportPayrollFileQuery request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var run = await PayrollSupport.Runs(db).AsNoTracking().SingleOrDefaultAsync(r => r.Id == request.RunId, cancellationToken);
        if (run is null)
        {
            return Error.NotFound("HR-29", "Errors.Hr.RunNotFound");
        }

        if (run.Status == PayrollRunStatus.Draft)
        {
            return Error.BusinessRule("HR-29", "Errors.Hr.RunNotApproved");
        }

        var settings = await HrSupport.SettingsAsync(db, cancellationToken);
        var ids = run.Lines.Select(l => l.EmployeeId).ToList();
        var people = await db.Set<Employee>().AsNoTracking().Where(e => ids.Contains(e.Id))
            .Select(e => new Person(e.Id, e.CivilId, e.Nationality, e.BankName, e.BankAccountNumber, e.Iban, e.SocialInsuranceNumber, e.SocialInsuranceApplies))
            .ToDictionaryAsync(p => p.Id, cancellationToken);
        var lines = run.Lines.OrderBy(l => l.EmployeeNumber, StringComparer.Ordinal).ToList();
        var period = $"{run.Year:0000}-{run.Month:00}";

        ReportFile file;
        switch (request.File)
        {
            case PayrollFile.BankTransfer:
                file = new ReportFile($"salary-transfer-{period}.csv", CsvType, BankCsv(lines, people, period));
                break;
            case PayrollFile.Pasi:
                file = new ReportFile($"pasi-{period}.xlsx", ExcelType, exporter.ToExcel($"PASI {period}", [PasiTable(lines, people, settings, period)]));
                break;
            default:
                file = new ReportFile($"payroll-register-{period}.xlsx", ExcelType, exporter.ToExcel($"Payroll {period}", [RegisterTable(lines, period)]));
                break;
        }

        audit.Record("Payroll.Exported", nameof(PayrollRun), run.Id.ToString(), newValues: new { File = request.File.ToString(), run.Year, run.Month, Employees = lines.Count });
        return file;
    }

    private sealed record Person(Guid Id, string? CivilId, string? Nationality, string? BankName, string? Account, string? Iban, string? InsuranceNumber, bool InsuranceApplies);

    /// <summary>The account a salary goes to: the IBAN when there is one, the account number otherwise. Empty when the employee has neither.</summary>
    private static string AccountOf(Person? person) =>
        !string.IsNullOrWhiteSpace(person?.Iban) ? person!.Iban!.Replace(" ", string.Empty, StringComparison.Ordinal) : person?.Account?.Trim() ?? string.Empty;

    private static byte[] BankCsv(List<PayrollLine> lines, Dictionary<Guid, Person> people, string period)
    {
        var text = new StringBuilder();
        text.AppendLine("Employee No,Civil ID,Name,Bank,Account / IBAN,Amount,Currency,Period");
        foreach (var line in lines.Where(l => l.Net.Amount > 0m))
        {
            people.TryGetValue(line.EmployeeId, out var person);
            var account = AccountOf(person);
            text.AppendJoin(',',
                Csv(line.EmployeeNumber),
                Csv(person?.CivilId),
                Csv(line.EmployeeName),
                Csv(person?.BankName),
                Csv(account.Length == 0 ? "MISSING" : account),
                line.Net.Amount.ToString("0.000", CultureInfo.InvariantCulture),
                "OMR",
                period).AppendLine();
        }

        // The byte order mark lets Excel read the Arabic names correctly; banks' import tools ignore it.
        return [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(text.ToString())];
    }

    private static string Csv(string? value)
    {
        var text = value ?? string.Empty;
        // A cell that starts with a formula character is made text, so opening the file in Excel never runs it.
        if (text.Length > 0 && "=+-@".Contains(text[0], StringComparison.Ordinal))
        {
            text = "'" + text;
        }

        return text.Contains(',', StringComparison.Ordinal) || text.Contains('"', StringComparison.Ordinal) || text.Contains('\n', StringComparison.Ordinal)
            ? "\"" + text.Replace("\"", "\"\"", StringComparison.Ordinal) + "\""
            : text;
    }

    private static ReportTable PasiTable(List<PayrollLine> lines, Dictionary<Guid, Person> people, HrSettings settings, string period)
    {
        var rows = new List<IReadOnlyList<object?>>();
        decimal insurable = 0m, employee = 0m, employer = 0m;
        foreach (var line in lines)
        {
            people.TryGetValue(line.EmployeeId, out var person);
            if (person is null || !person.InsuranceApplies)
            {
                continue;
            }

            var fixedPay = line.Basic.Amount + line.Housing.Amount + line.Transport.Amount + line.Other.Amount;
            var wage = Math.Min(fixedPay, settings.SocialInsuranceCap.Amount);
            rows.Add([line.EmployeeNumber, person.InsuranceNumber, line.EmployeeName, person.CivilId, person.Nationality, wage, line.SocialEmployee.Amount, line.SocialEmployer.Amount, line.SocialEmployee.Amount + line.SocialEmployer.Amount]);
            insurable += wage;
            employee += line.SocialEmployee.Amount;
            employer += line.SocialEmployer.Amount;
        }

        rows.Add(["Total", null, null, null, null, insurable, employee, employer, employee + employer]);
        return new ReportTable($"PASI {period}", ["Employee No", "Insurance No", "Name", "Civil ID", "Nationality", "Insurable salary", "Employee share", "Employer share", "Total"], rows);
    }

    private static ReportTable RegisterTable(List<PayrollLine> lines, string period)
    {
        var rows = lines.Select(l => (IReadOnlyList<object?>)
        [
            l.EmployeeNumber, l.EmployeeName, l.EntitledDays, l.AbsentDays, l.UnpaidLeaveDays, l.OvertimeMinutes,
            l.Basic.Amount, l.Housing.Amount, l.Transport.Amount, l.Other.Amount, l.Overtime.Amount, l.Additions.Amount, l.Gross.Amount,
            l.Absence.Amount, l.SocialEmployee.Amount, l.Loan.Amount, l.OtherDeductions.Amount, l.Deductions.Amount, l.Net.Amount, l.SocialEmployer.Amount,
        ]).ToList();
        rows.Add(
        [
            "Total", null, null, null, null, lines.Sum(l => l.OvertimeMinutes),
            lines.Sum(l => l.Basic.Amount), lines.Sum(l => l.Housing.Amount), lines.Sum(l => l.Transport.Amount), lines.Sum(l => l.Other.Amount), lines.Sum(l => l.Overtime.Amount), lines.Sum(l => l.Additions.Amount), lines.Sum(l => l.Gross.Amount),
            lines.Sum(l => l.Absence.Amount), lines.Sum(l => l.SocialEmployee.Amount), lines.Sum(l => l.Loan.Amount), lines.Sum(l => l.OtherDeductions.Amount), lines.Sum(l => l.Deductions.Amount), lines.Sum(l => l.Net.Amount), lines.Sum(l => l.SocialEmployer.Amount),
        ]);
        return new ReportTable($"Payroll {period}", ["Employee No", "Name", "Paid days", "Absent days", "Unpaid leave days", "Overtime minutes", "Basic", "Housing", "Transport", "Other", "Overtime", "Additions", "Gross", "Absence", "Social (employee)", "Loan", "Other deductions", "Deductions", "Net", "Social (employer)"], rows);
    }
}
