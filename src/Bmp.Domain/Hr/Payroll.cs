using Bmp.Domain.Common;

namespace Bmp.Domain.Hr;

public enum LoanStatus
{
    Active,
    Settled,
    Cancelled,
}

public enum PayrollAdjustmentKind
{
    Addition,
    Deduction,
}

public enum PayrollRunStatus
{
    Draft,
    Approved,
    Paid,
}

/// <summary>HR-20: an advance or loan paid to an employee and taken back in monthly instalments with the salary.</summary>
public sealed class EmployeeLoan : TenantEntity, IHasRowVersion, IAudited
{
    private EmployeeLoan()
    {
    }

    public Guid EmployeeId { get; private set; }

    public Money Principal { get; private set; }

    public Money Installment { get; private set; }

    public Money Balance { get; private set; }

    /// <summary>The first payroll month the instalment is taken from.</summary>
    public int StartYear { get; private set; }

    public int StartMonth { get; private set; }

    public string? Reason { get; private set; }

    public LoanStatus Status { get; private set; }

    public byte[] RowVersion { get; private set; } = [];

    public static Result<EmployeeLoan> Create(Guid employeeId, Money principal, Money installment, int startYear, int startMonth, string? reason)
    {
        var errors = new Dictionary<string, string[]>();
        var loan = new EmployeeLoan
        {
            EmployeeId = employeeId,
            Principal = principal,
            Installment = installment,
            Balance = principal,
            StartYear = startYear,
            StartMonth = startMonth,
            Reason = HrText.Trim(reason, 250, errors, nameof(Reason)),
            Status = LoanStatus.Active,
        };
        if (principal.Amount <= 0m)
        {
            errors[nameof(Principal)] = ["Errors.Hr.LoanInvalid"];
        }

        if (installment.Amount <= 0m || installment > principal)
        {
            errors[nameof(Installment)] = ["Errors.Hr.LoanInvalid"];
        }

        if (startYear is < 2000 or > 2100 || startMonth is < 1 or > 12)
        {
            errors[nameof(StartMonth)] = ["Errors.Hr.PeriodInvalid"];
        }

        return HrText.Fail(errors) is { } error ? error : loan;
    }

    /// <summary>What the next payroll of this month takes: the instalment, or what is left of it.</summary>
    public Money DueIn(int year, int month) =>
        Status == LoanStatus.Active && (year, month).CompareTo((StartYear, StartMonth)) >= 0 ? Money.Min(Installment, Balance) : Money.Zero;

    public void Deduct(Money amount)
    {
        Balance = Money.Max(Balance - amount, Money.Zero);
        if (Balance.IsZero)
        {
            Status = LoanStatus.Settled;
        }
    }

    public Result Cancel()
    {
        if (Status != LoanStatus.Active || Balance != Principal)
        {
            return Error.BusinessRule("HR-20", "Errors.Hr.LoanCannotCancel");
        }

        Status = LoanStatus.Cancelled;
        return Result.Success();
    }
}

/// <summary>HR-21: a one-off bonus or deduction for one payroll month.</summary>
public sealed class PayrollAdjustment : TenantEntity, IHasRowVersion, IAudited
{
    private PayrollAdjustment()
    {
        Description = string.Empty;
    }

    public Guid EmployeeId { get; private set; }

    public int Year { get; private set; }

    public int Month { get; private set; }

    public PayrollAdjustmentKind Kind { get; private set; }

    public Money Amount { get; private set; }

    public string Description { get; private set; }

    /// <summary>The payroll run that took it. Null while it still waits for a run.</summary>
    public Guid? AppliedRunId { get; private set; }

    public byte[] RowVersion { get; private set; } = [];

    public static Result<PayrollAdjustment> Create(Guid employeeId, int year, int month, PayrollAdjustmentKind kind, Money amount, string description)
    {
        var errors = new Dictionary<string, string[]>();
        var adjustment = new PayrollAdjustment
        {
            EmployeeId = employeeId,
            Year = year,
            Month = month,
            Kind = kind,
            Amount = amount,
            Description = HrText.Required(description, 250, errors, nameof(Description)),
        };
        if (amount.Amount <= 0m)
        {
            errors[nameof(Amount)] = ["Errors.Hr.AmountInvalid"];
        }

        if (year is < 2000 or > 2100 || month is < 1 or > 12)
        {
            errors[nameof(Month)] = ["Errors.Hr.PeriodInvalid"];
        }

        return HrText.Fail(errors) is { } error ? error : adjustment;
    }

    public void AppliedBy(Guid? runId) => AppliedRunId = runId;
}

/// <summary>What one employee earned and lost in a month; the inputs of <see cref="PayrollCalculator"/>.</summary>
public sealed record PayrollInput(
    Money Basic, Money Housing, Money Transport, Money Other, bool SocialInsurance, decimal EntitledDays, decimal AbsentDays, decimal UnpaidLeaveDays,
    int OvertimeMinutes, Money Additions, Money OtherDeductions, Money LoanDue);

/// <summary>The figures of one payslip.</summary>
public sealed record PayrollFigures(
    Money Basic, Money Housing, Money Transport, Money Other, Money Overtime, Money Additions, Money Gross,
    Money Absence, Money SocialEmployee, Money SocialEmployer, Money Loan, Money OtherDeductions, Money Deductions, Money Net);

/// <summary>HR-22: the one place the monthly pay is worked out. Pure, so it is tested by itself.</summary>
public static class PayrollCalculator
{
    public static PayrollFigures Calculate(PayrollInput input, HrSettings settings)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(settings);

        var month = (decimal)settings.DaysPerMonth;
        var entitled = Math.Clamp(input.EntitledDays, 0m, month);
        Money Prorate(Money value) => Money.Of(value.Amount * entitled / month);

        var basic = Prorate(input.Basic);
        var housing = Prorate(input.Housing);
        var transport = Prorate(input.Transport);
        var other = Prorate(input.Other);
        var earnedFixed = basic + housing + transport + other;

        var fixedPay = input.Basic + input.Housing + input.Transport + input.Other;
        var absence = Money.Min(Money.Of(fixedPay.Amount / month * (input.AbsentDays + input.UnpaidLeaveDays)), earnedFixed);

        var hourly = input.Basic.Amount / month / settings.ShiftHours;
        var overtime = Money.Of(hourly * (input.OvertimeMinutes / 60m) * settings.OvertimeRate);

        var gross = earnedFixed + overtime + input.Additions;

        var insurable = Money.Min(earnedFixed, settings.SocialInsuranceCap);
        var socialEmployee = input.SocialInsurance ? insurable.Percent(settings.EmployeeSocialRate) : Money.Zero;
        var socialEmployer = input.SocialInsurance ? insurable.Percent(settings.EmployerSocialRate) : Money.Zero;

        var beforeLoan = gross - absence - socialEmployee - input.OtherDeductions;
        var loan = beforeLoan.Amount > 0m ? Money.Min(input.LoanDue, beforeLoan) : Money.Zero;
        var net = Money.Max(beforeLoan - loan, Money.Zero);
        var deductions = absence + socialEmployee + loan + input.OtherDeductions;

        return new PayrollFigures(basic, housing, transport, other, overtime, input.Additions, gross, absence, socialEmployee, socialEmployer, loan, input.OtherDeductions, deductions, net);
    }

    /// <summary>
    /// HR-23: the days of the month an employee is paid for, on the 30-day convention. A joiner is paid from the hire day and a leaver
    /// up to the last day; a month outside the employment is zero.
    /// </summary>
    public static decimal EntitledDays(int year, int month, DateOnly hireDate, DateOnly? terminationDate, int daysPerMonth)
    {
        var first = new DateOnly(year, month, 1);
        var last = first.AddMonths(1).AddDays(-1);
        if (hireDate > last || terminationDate is { } end && end < first)
        {
            return 0m;
        }

        var from = hireDate > first ? hireDate.Day : 1;
        var to = terminationDate is { } leave && leave < last ? leave.Day : daysPerMonth;
        var days = Math.Min(to, daysPerMonth) - from + 1;
        return Math.Clamp(days, 0, daysPerMonth);
    }
}

/// <summary>HR-24: the end-of-service gratuity and the unused annual leave paid out when an employee leaves.</summary>
public sealed record EndOfServiceFigures(decimal YearsOfService, Money Gratuity, decimal UnusedLeaveDays, Money LeavePay, Money Total);

public static class EndOfService
{
    /// <summary>
    /// Omani Labour Law: 15 days' basic pay for each of the first three years and 30 days for each year after, in proportion for part of a year.
    /// Unused annual leave is paid at the daily rate of the full monthly wage. An estimate for the payroll team to confirm, not legal advice.
    /// </summary>
    public static EndOfServiceFigures Calculate(DateOnly hireDate, DateOnly endDate, Money basic, Money fixedPay, decimal unusedLeaveDays, int daysPerMonth)
    {
        var served = endDate.DayNumber - hireDate.DayNumber + 1;
        var years = served <= 0 ? 0m : served / 365.25m;
        var daily = basic.Amount / daysPerMonth;
        var firstYears = Math.Min(years, 3m);
        var laterYears = Math.Max(years - 3m, 0m);
        var gratuity = Money.Of(daily * ((firstYears * 15m) + (laterYears * 30m)));
        var leave = unusedLeaveDays > 0m ? unusedLeaveDays : 0m;
        var leavePay = Money.Of(fixedPay.Amount / daysPerMonth * leave);
        return new EndOfServiceFigures(decimal.Truncate(years * 100m) / 100m, gratuity, leave, leavePay, gratuity + leavePay);
    }
}

/// <summary>HR-25: one payslip inside a run. The employee's name and pay are copied in so the slip never changes after the run.</summary>
public sealed class PayrollLine : TenantEntity
{
    private PayrollLine()
    {
        EmployeeNumber = EmployeeName = string.Empty;
    }

    public Guid RunId { get; private set; }

    public Guid EmployeeId { get; private set; }

    public string EmployeeNumber { get; private set; }

    public string EmployeeName { get; private set; }

    public decimal EntitledDays { get; private set; }

    public decimal AbsentDays { get; private set; }

    public decimal UnpaidLeaveDays { get; private set; }

    public int OvertimeMinutes { get; private set; }

    public Money Basic { get; private set; }

    public Money Housing { get; private set; }

    public Money Transport { get; private set; }

    public Money Other { get; private set; }

    public Money Overtime { get; private set; }

    public Money Additions { get; private set; }

    public Money Gross { get; private set; }

    public Money Absence { get; private set; }

    public Money SocialEmployee { get; private set; }

    public Money SocialEmployer { get; private set; }

    public Money Loan { get; private set; }

    public Money OtherDeductions { get; private set; }

    public Money Deductions { get; private set; }

    public Money Net { get; private set; }

    public static PayrollLine From(Employee employee, PayrollInput input, PayrollFigures figures)
    {
        ArgumentNullException.ThrowIfNull(employee);
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(figures);
        return new PayrollLine
        {
            EmployeeId = employee.Id,
            EmployeeNumber = employee.EmployeeNumber,
            EmployeeName = employee.FullName,
            EntitledDays = input.EntitledDays,
            AbsentDays = input.AbsentDays,
            UnpaidLeaveDays = input.UnpaidLeaveDays,
            OvertimeMinutes = input.OvertimeMinutes,
            Basic = figures.Basic,
            Housing = figures.Housing,
            Transport = figures.Transport,
            Other = figures.Other,
            Overtime = figures.Overtime,
            Additions = figures.Additions,
            Gross = figures.Gross,
            Absence = figures.Absence,
            SocialEmployee = figures.SocialEmployee,
            SocialEmployer = figures.SocialEmployer,
            Loan = figures.Loan,
            OtherDeductions = figures.OtherDeductions,
            Deductions = figures.Deductions,
            Net = figures.Net,
        };
    }
}

/// <summary>
/// HR-26: the payroll of one month. A draft can be rebuilt or deleted; approving locks it and takes the loan instalments; paying posts the expense.
/// </summary>
public sealed class PayrollRun : TenantEntity, IHasRowVersion, IAudited
{
    private readonly List<PayrollLine> _lines = [];

    private PayrollRun()
    {
    }

    public int Year { get; private set; }

    public int Month { get; private set; }

    public Guid BranchId { get; private set; }

    public PayrollRunStatus Status { get; private set; }

    public Money TotalGross { get; private set; }

    public Money TotalDeductions { get; private set; }

    public Money TotalNet { get; private set; }

    public Money TotalEmployerSocial { get; private set; }

    public Guid? ApprovedBy { get; private set; }

    public DateTime? ApprovedAtUtc { get; private set; }

    public Guid? FinancialAccountId { get; private set; }

    public Guid? ExpenseId { get; private set; }

    public DateTime? PaidAtUtc { get; private set; }

    public IReadOnlyCollection<PayrollLine> Lines => _lines;

    public byte[] RowVersion { get; private set; } = [];

    public static Result<PayrollRun> Create(int year, int month, Guid branchId)
    {
        if (year is < 2000 or > 2100 || month is < 1 or > 12)
        {
            return Error.Validation("HR-26", "Errors.Hr.PeriodInvalid");
        }

        return new PayrollRun { Year = year, Month = month, BranchId = branchId, Status = PayrollRunStatus.Draft };
    }

    /// <summary>Replaces the payslips of a draft and recomputes the totals.</summary>
    public Result SetLines(IEnumerable<PayrollLine> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        if (Status != PayrollRunStatus.Draft)
        {
            return Error.BusinessRule("HR-26", "Errors.Hr.RunNotDraft");
        }

        _lines.Clear();
        _lines.AddRange(lines);
        TotalGross = Money.Sum(_lines.Select(l => l.Gross));
        TotalDeductions = Money.Sum(_lines.Select(l => l.Deductions));
        TotalNet = Money.Sum(_lines.Select(l => l.Net));
        TotalEmployerSocial = Money.Sum(_lines.Select(l => l.SocialEmployer));
        return Result.Success();
    }

    public Result Approve(Guid userId, DateTime nowUtc)
    {
        if (Status != PayrollRunStatus.Draft)
        {
            return Error.BusinessRule("HR-26", "Errors.Hr.RunNotDraft");
        }

        if (_lines.Count == 0)
        {
            return Error.BusinessRule("HR-26", "Errors.Hr.RunEmpty");
        }

        Status = PayrollRunStatus.Approved;
        ApprovedBy = userId;
        ApprovedAtUtc = nowUtc;
        return Result.Success();
    }

    public Result MarkPaid(Guid accountId, Guid expenseId, DateTime nowUtc)
    {
        if (Status != PayrollRunStatus.Approved)
        {
            return Error.BusinessRule("HR-26", "Errors.Hr.RunNotApproved");
        }

        Status = PayrollRunStatus.Paid;
        FinancialAccountId = accountId;
        ExpenseId = expenseId;
        PaidAtUtc = nowUtc;
        return Result.Success();
    }

    public bool CanDelete => Status == PayrollRunStatus.Draft;
}
