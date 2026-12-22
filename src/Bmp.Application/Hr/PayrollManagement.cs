using Bmp.Application.Abstractions;
using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Authorization;
using Bmp.Application.Catalog;
using Bmp.Application.Finance;
using Bmp.Application.Inventory;
using Bmp.Domain.Common;
using Bmp.Domain.Core;
using Bmp.Domain.Finance;
using Bmp.Domain.Hr;
using Bmp.Domain.Numbering;
using Bmp.Domain.Platform;
using Microsoft.EntityFrameworkCore;

namespace Bmp.Application.Hr;

// ---- Loans (HR-20) ------------------------------------------------------------------------------------------------

public sealed record LoanView(
    Guid Id, Guid EmployeeId, string EmployeeNumber, string EmployeeName, decimal Principal, decimal Installment, decimal Balance, int StartYear, int StartMonth, string? Reason, LoanStatus Status);

public sealed record ListLoansQuery(Guid? EmployeeId = null, LoanStatus? Status = null) : IQuery<Result<IReadOnlyList<LoanView>>>;

public sealed record CreateLoanCommand(Guid EmployeeId, decimal Principal, decimal Installment, int StartYear, int StartMonth, string? Reason) : ICommand<Result<Guid>>;

public sealed record CancelLoanCommand(Guid Id) : ICommand<Result>;

// ---- Adjustments (HR-21) ------------------------------------------------------------------------------------------

public sealed record PayrollAdjustmentView(
    Guid Id, Guid EmployeeId, string EmployeeNumber, string EmployeeName, int Year, int Month, PayrollAdjustmentKind Kind, decimal Amount, string Description, bool Applied);

public sealed record ListPayrollAdjustmentsQuery(int? Year = null, int? Month = null, Guid? EmployeeId = null) : IQuery<Result<IReadOnlyList<PayrollAdjustmentView>>>;

public sealed record CreatePayrollAdjustmentCommand(Guid EmployeeId, int Year, int Month, PayrollAdjustmentKind Kind, decimal Amount, string Description) : ICommand<Result<Guid>>;

public sealed record DeletePayrollAdjustmentCommand(Guid Id) : ICommand<Result>;

// ---- Runs and payslips (HR-26) ------------------------------------------------------------------------------------

public sealed record PayrollRunSummary(
    Guid Id, int Year, int Month, PayrollRunStatus Status, Guid BranchId, int Employees, decimal TotalGross, decimal TotalDeductions, decimal TotalNet, decimal TotalEmployerSocial,
    Guid? ExpenseId, DateTime? PaidAtUtc);

public sealed record PayslipLineView(
    Guid EmployeeId, string Number, string Name, decimal EntitledDays, decimal AbsentDays, decimal UnpaidLeaveDays, int OvertimeMinutes,
    decimal Basic, decimal Housing, decimal Transport, decimal Other, decimal Overtime, decimal Additions, decimal Gross,
    decimal Absence, decimal SocialEmployee, decimal SocialEmployer, decimal Loan, decimal OtherDeductions, decimal Deductions, decimal Net);

public sealed record PayrollRunView(PayrollRunSummary Run, IReadOnlyList<PayslipLineView> Lines);

public sealed record PayslipView(
    PayrollRunSummary Run, PayslipLineView Line, string Company, string? CompanyAr, string? Department, string? DepartmentAr, string? Position, string? PositionAr,
    DateOnly? HireDate, string? BankName, string? BankAccountNumber, string? Iban, string CurrencyCode);

public sealed record ListPayrollRunsQuery : IQuery<Result<IReadOnlyList<PayrollRunSummary>>>;

public sealed record GetPayrollRunQuery(Guid Id) : IQuery<Result<PayrollRunView>>;

public sealed record GetPayslipQuery(Guid RunId, Guid EmployeeId) : IQuery<Result<PayslipView>>;

public sealed record CreatePayrollRunCommand(int Year, int Month, Guid? BranchId) : ICommand<Result<Guid>>;

public sealed record RebuildPayrollRunCommand(Guid Id) : ICommand<Result>;

public sealed record DeletePayrollRunCommand(Guid Id) : ICommand<Result>;

public sealed record ApprovePayrollRunCommand(Guid Id) : ICommand<Result>;

public sealed record PayPayrollRunCommand(Guid Id, Guid FinancialAccountId, DateOnly? Date) : ICommand<Result>;

internal static class PayrollSupport
{
    public const string ExpenseCategoryCode = "PAYROLL";

    public static PayrollRunSummary Summary(PayrollRun r) => new(
        r.Id, r.Year, r.Month, r.Status, r.BranchId, r.Lines.Count, r.TotalGross.Amount, r.TotalDeductions.Amount, r.TotalNet.Amount, r.TotalEmployerSocial.Amount, r.ExpenseId, r.PaidAtUtc);

    public static PayslipLineView Line(PayrollLine l) => new(
        l.EmployeeId, l.EmployeeNumber, l.EmployeeName, l.EntitledDays, l.AbsentDays, l.UnpaidLeaveDays, l.OvertimeMinutes, l.Basic.Amount, l.Housing.Amount, l.Transport.Amount,
        l.Other.Amount, l.Overtime.Amount, l.Additions.Amount, l.Gross.Amount, l.Absence.Amount, l.SocialEmployee.Amount, l.SocialEmployer.Amount, l.Loan.Amount, l.OtherDeductions.Amount,
        l.Deductions.Amount, l.Net.Amount);

    public static IQueryable<PayrollRun> Runs(IAppDbContext db) => db.Set<PayrollRun>().Include(r => r.Lines);

    /// <summary>
    /// HR-22: works out the payslips of a month for everyone employed in it. Adjustments that are free, or already held by this run, are
    /// taken and tied to the run; loan instalments are only taken when the run is approved.
    /// </summary>
    public static async Task<List<PayrollLine>> BuildLinesAsync(IAppDbContext db, int year, int month, Guid? runId, CancellationToken cancellationToken)
    {
        var first = new DateOnly(year, month, 1);
        var last = first.AddMonths(1).AddDays(-1);
        var settings = await HrSupport.SettingsAsync(db, cancellationToken);
        var employees = await db.Set<Employee>().AsNoTracking()
            .Where(e => e.HireDate <= last && (e.TerminationDate == null || e.TerminationDate >= first))
            .OrderBy(e => e.EmployeeNumber).ToListAsync(cancellationToken);
        // Money is stored through a converter, so "has a salary" is checked here and not in SQL.
        employees = [.. employees.Where(e => e.BasicSalary.Amount > 0)];
        var ids = employees.Select(e => e.Id).ToList();

        var attendance = await db.Set<AttendanceRecord>().AsNoTracking().Where(r => r.Date >= first && r.Date <= last && ids.Contains(r.EmployeeId)).ToListAsync(cancellationToken);
        var holidays = await LeaveSupport.HolidaysAsync(db, first, last, cancellationToken);
        var types = await db.Set<LeaveType>().AsNoTracking().ToDictionaryAsync(t => t.Id, cancellationToken);
        var leaves = await db.Set<LeaveRequest>().AsNoTracking()
            .Where(r => r.Status == LeaveRequestStatus.Approved && r.StartDate <= last && r.EndDate >= first && ids.Contains(r.EmployeeId)).ToListAsync(cancellationToken);
        var adjustments = await db.Set<PayrollAdjustment>().Where(a => a.Year == year && a.Month == month && ids.Contains(a.EmployeeId) && (a.AppliedRunId == null || a.AppliedRunId == runId)).ToListAsync(cancellationToken);
        var loans = await db.Set<EmployeeLoan>().AsNoTracking().Where(l => l.Status == LoanStatus.Active && ids.Contains(l.EmployeeId)).ToListAsync(cancellationToken);

        var lines = new List<PayrollLine>();
        foreach (var e in employees)
        {
            var entitled = PayrollCalculator.EntitledDays(year, month, e.HireDate, e.TerminationDate, settings.DaysPerMonth);
            if (entitled <= 0m)
            {
                continue;
            }

            var mine = attendance.Where(r => r.EmployeeId == e.Id).ToList();
            var unpaid = leaves.Where(l => l.EmployeeId == e.Id && types.TryGetValue(l.LeaveTypeId, out var t) && !t.IsPaid).Sum(l =>
                LeaveCalendar.CountDays(l.StartDate < first ? first : l.StartDate, l.EndDate > last ? last : l.EndDate, settings, holidays, types[l.LeaveTypeId].CountsCalendarDays));
            var mineAdjustments = adjustments.Where(a => a.EmployeeId == e.Id).ToList();
            var additions = Money.Sum(mineAdjustments.Where(a => a.Kind == PayrollAdjustmentKind.Addition).Select(a => a.Amount));
            var deductions = Money.Sum(mineAdjustments.Where(a => a.Kind == PayrollAdjustmentKind.Deduction).Select(a => a.Amount));
            var loanDue = Money.Sum(loans.Where(l => l.EmployeeId == e.Id).Select(l => l.DueIn(year, month)));

            var input = new PayrollInput(
                e.BasicSalary, e.HousingAllowance, e.TransportAllowance, e.OtherAllowance, e.SocialInsuranceApplies, entitled,
                mine.Count(r => r.Status == AttendanceStatus.Absent), unpaid, mine.Sum(r => r.OvertimeMinutes), additions, deductions, loanDue);
            lines.Add(PayrollLine.From(e, input, PayrollCalculator.Calculate(input, settings)));
        }

        return lines;
    }

    /// <summary>Ties the month's free adjustments to the run, so they cannot be taken twice.</summary>
    public static void HoldAdjustments(IEnumerable<PayrollAdjustment> adjustments, Guid runId, IReadOnlySet<Guid> employeeIds)
    {
        foreach (var adjustment in adjustments.Where(a => employeeIds.Contains(a.EmployeeId) && a.AppliedRunId is null))
        {
            adjustment.AppliedBy(runId);
        }
    }

    public static async Task ReleaseAdjustmentsAsync(IAppDbContext db, Guid runId, CancellationToken cancellationToken)
    {
        foreach (var adjustment in await db.Set<PayrollAdjustment>().Where(a => a.AppliedRunId == runId).ToListAsync(cancellationToken))
        {
            adjustment.AppliedBy(null);
        }
    }
}

[RequiresPermission(Permissions.Payroll.View)]
[RequiresModule(ModuleCodes.Hr)]
public sealed class ListLoansHandler(IAppDbContext db) : IHandler<ListLoansQuery, Result<IReadOnlyList<LoanView>>>
{
    public async Task<Result<IReadOnlyList<LoanView>>> HandleAsync(ListLoansQuery request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var query = db.Set<EmployeeLoan>().AsNoTracking().AsQueryable();
        if (request.EmployeeId is { } employee)
        {
            query = query.Where(l => l.EmployeeId == employee);
        }

        if (request.Status is { } status)
        {
            query = query.Where(l => l.Status == status);
        }

        var rows = await query.OrderByDescending(l => l.CreatedAtUtc).ToListAsync(cancellationToken);
        var ids = rows.Select(l => l.EmployeeId).Distinct().ToList();
        var employees = await db.Set<Employee>().AsNoTracking().Where(e => ids.Contains(e.Id)).ToDictionaryAsync(e => e.Id, cancellationToken);
        return Result.Success<IReadOnlyList<LoanView>>(
        [
            .. rows.Select(l => new LoanView(
                l.Id, l.EmployeeId, employees.GetValueOrDefault(l.EmployeeId)?.EmployeeNumber ?? string.Empty, employees.GetValueOrDefault(l.EmployeeId)?.FullName ?? string.Empty,
                l.Principal.Amount, l.Installment.Amount, l.Balance.Amount, l.StartYear, l.StartMonth, l.Reason, l.Status)),
        ]);
    }
}

[RequiresPermission(Permissions.Payroll.Manage)]
[RequiresModule(ModuleCodes.Hr)]
public sealed class CreateLoanHandler(IAppDbContext db, IAuditWriter audit) : IHandler<CreateLoanCommand, Result<Guid>>
{
    public async Task<Result<Guid>> HandleAsync(CreateLoanCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!await db.Set<Employee>().AnyAsync(e => e.Id == request.EmployeeId && e.Status == EmployeeStatus.Active, cancellationToken))
        {
            return Error.NotFound("HR-3", "Errors.Hr.EmployeeNotFound");
        }

        var loan = EmployeeLoan.Create(request.EmployeeId, Money.Of(request.Principal), Money.Of(request.Installment), request.StartYear, request.StartMonth, request.Reason);
        if (loan.IsFailure)
        {
            return loan.Error;
        }

        db.Set<EmployeeLoan>().Add(loan.Value);
        audit.Record("EmployeeLoan.Created", nameof(EmployeeLoan), loan.Value.Id.ToString(), newValues: new { request.Principal, request.Installment });
        var saved = await HrSupport.SaveAsync(db, cancellationToken);
        return saved.IsFailure ? saved.Error : loan.Value.Id;
    }
}

[RequiresPermission(Permissions.Payroll.Manage)]
[RequiresModule(ModuleCodes.Hr)]
public sealed class CancelLoanHandler(IAppDbContext db, IAuditWriter audit) : IHandler<CancelLoanCommand, Result>
{
    public async Task<Result> HandleAsync(CancelLoanCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var loan = await db.Set<EmployeeLoan>().SingleOrDefaultAsync(l => l.Id == request.Id, cancellationToken);
        if (loan is null)
        {
            return Error.NotFound("HR-20", "Errors.Hr.LoanNotFound");
        }

        var cancelled = loan.Cancel();
        if (cancelled.IsFailure)
        {
            return cancelled;
        }

        audit.Record("EmployeeLoan.Cancelled", nameof(EmployeeLoan), request.Id.ToString());
        return await HrSupport.SaveAsync(db, cancellationToken);
    }
}

[RequiresPermission(Permissions.Payroll.View)]
[RequiresModule(ModuleCodes.Hr)]
public sealed class ListPayrollAdjustmentsHandler(IAppDbContext db) : IHandler<ListPayrollAdjustmentsQuery, Result<IReadOnlyList<PayrollAdjustmentView>>>
{
    public async Task<Result<IReadOnlyList<PayrollAdjustmentView>>> HandleAsync(ListPayrollAdjustmentsQuery request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var query = db.Set<PayrollAdjustment>().AsNoTracking().AsQueryable();
        if (request.Year is { } year)
        {
            query = query.Where(a => a.Year == year);
        }

        if (request.Month is { } month)
        {
            query = query.Where(a => a.Month == month);
        }

        if (request.EmployeeId is { } employee)
        {
            query = query.Where(a => a.EmployeeId == employee);
        }

        var rows = await query.OrderByDescending(a => a.Year).ThenByDescending(a => a.Month).ThenByDescending(a => a.CreatedAtUtc).ToListAsync(cancellationToken);
        var ids = rows.Select(a => a.EmployeeId).Distinct().ToList();
        var employees = await db.Set<Employee>().AsNoTracking().Where(e => ids.Contains(e.Id)).ToDictionaryAsync(e => e.Id, cancellationToken);
        return Result.Success<IReadOnlyList<PayrollAdjustmentView>>(
        [
            .. rows.Select(a => new PayrollAdjustmentView(
                a.Id, a.EmployeeId, employees.GetValueOrDefault(a.EmployeeId)?.EmployeeNumber ?? string.Empty, employees.GetValueOrDefault(a.EmployeeId)?.FullName ?? string.Empty,
                a.Year, a.Month, a.Kind, a.Amount.Amount, a.Description, a.AppliedRunId is not null)),
        ]);
    }
}

[RequiresPermission(Permissions.Payroll.Manage)]
[RequiresModule(ModuleCodes.Hr)]
public sealed class CreatePayrollAdjustmentHandler(IAppDbContext db, IAuditWriter audit) : IHandler<CreatePayrollAdjustmentCommand, Result<Guid>>
{
    public async Task<Result<Guid>> HandleAsync(CreatePayrollAdjustmentCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!await db.Set<Employee>().AnyAsync(e => e.Id == request.EmployeeId, cancellationToken))
        {
            return Error.NotFound("HR-3", "Errors.Hr.EmployeeNotFound");
        }

        var year = request.Year;
        var month = request.Month;
        if (await db.Set<PayrollRun>().AnyAsync(r => r.Year == year && r.Month == month && r.Status != PayrollRunStatus.Draft, cancellationToken))
        {
            return Error.BusinessRule("HR-21", "Errors.Hr.PeriodClosed");
        }

        var adjustment = PayrollAdjustment.Create(request.EmployeeId, year, month, request.Kind, Money.Of(request.Amount), request.Description);
        if (adjustment.IsFailure)
        {
            return adjustment.Error;
        }

        db.Set<PayrollAdjustment>().Add(adjustment.Value);
        audit.Record("PayrollAdjustment.Created", nameof(PayrollAdjustment), adjustment.Value.Id.ToString(), newValues: new { request.Kind, request.Amount });
        var saved = await HrSupport.SaveAsync(db, cancellationToken);
        return saved.IsFailure ? saved.Error : adjustment.Value.Id;
    }
}

[RequiresPermission(Permissions.Payroll.Manage)]
[RequiresModule(ModuleCodes.Hr)]
public sealed class DeletePayrollAdjustmentHandler(IAppDbContext db, IAuditWriter audit) : IHandler<DeletePayrollAdjustmentCommand, Result>
{
    public async Task<Result> HandleAsync(DeletePayrollAdjustmentCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var adjustment = await db.Set<PayrollAdjustment>().SingleOrDefaultAsync(a => a.Id == request.Id, cancellationToken);
        if (adjustment is null)
        {
            return Error.NotFound("HR-21", "Errors.Hr.AdjustmentNotFound");
        }

        if (adjustment.AppliedRunId is { } runId)
        {
            var status = await db.Set<PayrollRun>().Where(r => r.Id == runId).Select(r => (PayrollRunStatus?)r.Status).SingleOrDefaultAsync(cancellationToken);
            if (status is not null and not PayrollRunStatus.Draft)
            {
                return Error.BusinessRule("HR-21", "Errors.Hr.PeriodClosed");
            }
        }

        db.Set<PayrollAdjustment>().Remove(adjustment);
        audit.Record("PayrollAdjustment.Deleted", nameof(PayrollAdjustment), request.Id.ToString());
        return await HrSupport.SaveAsync(db, cancellationToken);
    }
}

[RequiresPermission(Permissions.Payroll.View)]
[RequiresModule(ModuleCodes.Hr)]
public sealed class ListPayrollRunsHandler(IAppDbContext db) : IHandler<ListPayrollRunsQuery, Result<IReadOnlyList<PayrollRunSummary>>>
{
    public async Task<Result<IReadOnlyList<PayrollRunSummary>>> HandleAsync(ListPayrollRunsQuery request, CancellationToken cancellationToken = default)
    {
        var runs = await PayrollSupport.Runs(db).AsNoTracking().OrderByDescending(r => r.Year).ThenByDescending(r => r.Month).ToListAsync(cancellationToken);
        return Result.Success<IReadOnlyList<PayrollRunSummary>>([.. runs.Select(PayrollSupport.Summary)]);
    }
}

[RequiresPermission(Permissions.Payroll.View)]
[RequiresModule(ModuleCodes.Hr)]
public sealed class GetPayrollRunHandler(IAppDbContext db) : IHandler<GetPayrollRunQuery, Result<PayrollRunView>>
{
    public async Task<Result<PayrollRunView>> HandleAsync(GetPayrollRunQuery request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var run = await PayrollSupport.Runs(db).AsNoTracking().SingleOrDefaultAsync(r => r.Id == request.Id, cancellationToken);
        return run is null
            ? Error.NotFound("HR-26", "Errors.Hr.RunNotFound")
            : new PayrollRunView(PayrollSupport.Summary(run), [.. run.Lines.OrderBy(l => l.EmployeeNumber).Select(PayrollSupport.Line)]);
    }
}

[RequiresPermission(Permissions.Payroll.View)]
[RequiresModule(ModuleCodes.Hr)]
public sealed class GetPayslipHandler(IAppDbContext db, ITenantContext tenant) : IHandler<GetPayslipQuery, Result<PayslipView>>
{
    public async Task<Result<PayslipView>> HandleAsync(GetPayslipQuery request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return await Payslips.LoadAsync(db, tenant, request.RunId, request.EmployeeId, mustBeApproved: false, cancellationToken);
    }
}

internal static class Payslips
{
    public static async Task<Result<PayslipView>> LoadAsync(IAppDbContext db, ITenantContext tenant, Guid runId, Guid employeeId, bool mustBeApproved, CancellationToken cancellationToken)
    {
        var run = await PayrollSupport.Runs(db).AsNoTracking().SingleOrDefaultAsync(r => r.Id == runId, cancellationToken);
        var line = run?.Lines.SingleOrDefault(l => l.EmployeeId == employeeId);
        if (run is null || line is null || (mustBeApproved && run.Status == PayrollRunStatus.Draft))
        {
            return Error.NotFound("HR-26", "Errors.Hr.RunNotFound");
        }

        var employee = await db.Set<Employee>().AsNoTracking().SingleAsync(e => e.Id == employeeId, cancellationToken);
        var department = employee.DepartmentId is { } d ? await db.Set<Department>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == d, cancellationToken) : null;
        var position = employee.PositionId is { } p ? await db.Set<JobPosition>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == p, cancellationToken) : null;
        var activity = await db.Set<Activity>().AsNoTracking().SingleAsync(a => a.Id == tenant.ActivityId, cancellationToken);
        return new PayslipView(
            PayrollSupport.Summary(run), PayrollSupport.Line(line), activity.Name, activity.NameAr, department?.Name, department?.NameAr, position?.Name, position?.NameAr,
            employee.HireDate, employee.BankName, employee.BankAccountNumber, employee.Iban, activity.CurrencyCode);
    }
}

[RequiresPermission(Permissions.Payroll.Manage)]
[RequiresModule(ModuleCodes.Hr)]
public sealed class CreatePayrollRunHandler(IAppDbContext db, IAuditWriter audit, IBranchAccess branches) : IHandler<CreatePayrollRunCommand, Result<Guid>>
{
    public async Task<Result<Guid>> HandleAsync(CreatePayrollRunCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var year = request.Year;
        var month = request.Month;
        if (await db.Set<PayrollRun>().AnyAsync(r => r.Year == year && r.Month == month, cancellationToken))
        {
            return Error.Conflict("HR-26", "Errors.Hr.RunExists");
        }

        var branchId = request.BranchId ?? await db.Set<Branch>().AsNoTracking().Where(b => b.IsMain).Select(b => b.Id).FirstOrDefaultAsync(cancellationToken);
        if (branchId == Guid.Empty || !await db.Set<Branch>().AnyAsync(b => b.Id == branchId, cancellationToken))
        {
            return Error.NotFound("BRN-3", "Errors.Branches.NotFound");
        }

        if (!await branches.CanAccessAsync(branchId, cancellationToken))
        {
            return Error.Forbidden("BRN-3", "Errors.Branches.NoAccess");
        }

        var run = PayrollRun.Create(year, month, branchId);
        if (run.IsFailure)
        {
            return run.Error;
        }

        var lines = await PayrollSupport.BuildLinesAsync(db, year, month, run.Value.Id, cancellationToken);
        if (lines.Count == 0)
        {
            return Error.BusinessRule("HR-26", "Errors.Hr.RunNoEmployees");
        }

        run.Value.SetLines(lines);
        db.Set<PayrollRun>().Add(run.Value);
        await HoldAsync(db, run.Value, year, month, cancellationToken);
        audit.Record("PayrollRun.Created", nameof(PayrollRun), run.Value.Id.ToString(), newValues: new { year, month, lines = lines.Count });
        var saved = await HrSupport.SaveAsync(db, cancellationToken);
        return saved.IsFailure ? saved.Error : run.Value.Id;
    }

    internal static async Task HoldAsync(IAppDbContext db, PayrollRun run, int year, int month, CancellationToken cancellationToken)
    {
        var employeeIds = run.Lines.Select(l => l.EmployeeId).ToHashSet();
        var adjustments = await db.Set<PayrollAdjustment>().Where(a => a.Year == year && a.Month == month && a.AppliedRunId == null).ToListAsync(cancellationToken);
        PayrollSupport.HoldAdjustments(adjustments, run.Id, employeeIds);
    }
}

[RequiresPermission(Permissions.Payroll.Manage)]
[RequiresModule(ModuleCodes.Hr)]
public sealed class RebuildPayrollRunHandler(IAppDbContext db, IAuditWriter audit) : IHandler<RebuildPayrollRunCommand, Result>
{
    public async Task<Result> HandleAsync(RebuildPayrollRunCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var run = await PayrollSupport.Runs(db).SingleOrDefaultAsync(r => r.Id == request.Id, cancellationToken);
        if (run is null)
        {
            return Error.NotFound("HR-26", "Errors.Hr.RunNotFound");
        }

        if (run.Status != PayrollRunStatus.Draft)
        {
            return Error.BusinessRule("HR-26", "Errors.Hr.RunNotDraft");
        }

        await PayrollSupport.ReleaseAdjustmentsAsync(db, run.Id, cancellationToken);
        var lines = await PayrollSupport.BuildLinesAsync(db, run.Year, run.Month, run.Id, cancellationToken);
        if (lines.Count == 0)
        {
            db.DiscardChanges();
            return Error.BusinessRule("HR-26", "Errors.Hr.RunNoEmployees");
        }

        run.SetLines(lines);
        await CreatePayrollRunHandler.HoldAsync(db, run, run.Year, run.Month, cancellationToken);
        audit.Record("PayrollRun.Rebuilt", nameof(PayrollRun), request.Id.ToString());
        return await HrSupport.SaveAsync(db, cancellationToken);
    }
}

[RequiresPermission(Permissions.Payroll.Manage)]
[RequiresModule(ModuleCodes.Hr)]
public sealed class DeletePayrollRunHandler(IAppDbContext db, IAuditWriter audit) : IHandler<DeletePayrollRunCommand, Result>
{
    public async Task<Result> HandleAsync(DeletePayrollRunCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var run = await PayrollSupport.Runs(db).SingleOrDefaultAsync(r => r.Id == request.Id, cancellationToken);
        if (run is null)
        {
            return Error.NotFound("HR-26", "Errors.Hr.RunNotFound");
        }

        if (!run.CanDelete)
        {
            return Error.BusinessRule("HR-26", "Errors.Hr.RunNotDraft");
        }

        await PayrollSupport.ReleaseAdjustmentsAsync(db, run.Id, cancellationToken);
        db.Set<PayrollRun>().Remove(run);
        audit.Record("PayrollRun.Deleted", nameof(PayrollRun), request.Id.ToString());
        return await HrSupport.SaveAsync(db, cancellationToken);
    }
}

[RequiresPermission(Permissions.Payroll.Approve)]
[RequiresModule(ModuleCodes.Hr)]
public sealed class ApprovePayrollRunHandler(IAppDbContext db, IAuditWriter audit, IClock clock, ICurrentUser user) : IHandler<ApprovePayrollRunCommand, Result>
{
    public async Task<Result> HandleAsync(ApprovePayrollRunCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var run = await PayrollSupport.Runs(db).SingleOrDefaultAsync(r => r.Id == request.Id, cancellationToken);
        if (run is null)
        {
            return Error.NotFound("HR-26", "Errors.Hr.RunNotFound");
        }

        var approved = run.Approve(user.UserId, clock.UtcNow.UtcDateTime);
        if (approved.IsFailure)
        {
            return approved;
        }

        // HR-20: the instalments the payslips took are taken off the loans, oldest loan first.
        var employeeIds = run.Lines.Where(l => l.Loan.Amount > 0m).Select(l => l.EmployeeId).ToList();
        var loans = await db.Set<EmployeeLoan>().Where(l => l.Status == LoanStatus.Active && employeeIds.Contains(l.EmployeeId)).OrderBy(l => l.CreatedAtUtc).ToListAsync(cancellationToken);
        foreach (var line in run.Lines.Where(l => l.Loan.Amount > 0m))
        {
            var remaining = line.Loan;
            foreach (var loan in loans.Where(l => l.EmployeeId == line.EmployeeId))
            {
                var take = Money.Min(loan.DueIn(run.Year, run.Month), remaining);
                if (take.Amount > 0m)
                {
                    loan.Deduct(take);
                    remaining -= take;
                }
            }
        }

        audit.Record("PayrollRun.Approved", nameof(PayrollRun), request.Id.ToString(), newValues: new { run.TotalNet });
        return await HrSupport.SaveAsync(db, cancellationToken);
    }
}

[RequiresPermission(Permissions.Payroll.Approve)]
[RequiresModule(ModuleCodes.Hr)]
public sealed class PayPayrollRunHandler(
    IAppDbContext db, IClock clock, ITenantContext tenant, IBranchAccess branches, ITaxRateResolver taxRates, IDocumentNumbers numbers, IAuditWriter audit)
    : IHandler<PayPayrollRunCommand, Result>
{
    public async Task<Result> HandleAsync(PayPayrollRunCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var run = await PayrollSupport.Runs(db).SingleOrDefaultAsync(r => r.Id == request.Id, cancellationToken);
        if (run is null)
        {
            return Error.NotFound("HR-26", "Errors.Hr.RunNotFound");
        }

        if (run.Status != PayrollRunStatus.Approved)
        {
            return Error.BusinessRule("HR-26", "Errors.Hr.RunNotApproved");
        }

        if (run.TotalNet.Amount <= 0m)
        {
            return Error.BusinessRule("HR-26", "Errors.Hr.RunNothingToPay");
        }

        var category = await db.Set<ExpenseCategory>().SingleOrDefaultAsync(c => c.Code == PayrollSupport.ExpenseCategoryCode, cancellationToken);
        if (category is null)
        {
            var created = ExpenseCategory.Create(PayrollSupport.ExpenseCategoryCode, "Salaries and wages", "الرواتب والأجور");
            category = created.Value;
            db.Set<ExpenseCategory>().Add(category);
        }
        else if (!category.IsActive)
        {
            category.SetActive(true);
        }

        await db.SaveChangesAsync(cancellationToken);

        var description = $"Payroll {run.Year}-{run.Month:00}";
        var expense = await CashDocumentSupport.CreateAsync<Expense, ExpenseCategory>(
            db, clock, tenant, branches, taxRates, audit,
            new NewCashDocument(run.BranchId, category.Id, request.FinancialAccountId, request.Date, run.TotalNet.Amount, null, description),
            (date, today, tax) => Expense.Create(run.BranchId, category.Id, null, request.FinancialAccountId, date, today, description, tax),
            cancellationToken);
        if (expense.IsFailure)
        {
            return expense.Error;
        }

        var posted = await CashDocumentSupport.PostAsync<Expense>(db, branches, numbers, clock, audit, expense.Value, DocumentType.Expense, cancellationToken);
        if (posted.IsFailure)
        {
            return posted;
        }

        var paid = run.MarkPaid(request.FinancialAccountId, expense.Value, clock.UtcNow.UtcDateTime);
        if (paid.IsFailure)
        {
            return paid;
        }

        audit.Record("PayrollRun.Paid", nameof(PayrollRun), request.Id.ToString(), newValues: new { run.TotalNet, expense = expense.Value });
        return await HrSupport.SaveAsync(db, cancellationToken);
    }
}
