using Bmp.Domain.Common;
using Bmp.Domain.Hr;

namespace Bmp.Domain.Tests.Hr;

/// <summary>HR-1..HR-26: the employee file, leave, attendance and the monthly pay calculation.</summary>
public sealed class HrTests
{
    private static readonly HrSettings Settings = HrSettings.Oman();

    private static EmployeeDetails Details(string name = "Salim Al Balushi", DateOnly? hire = null, DateOnly? birth = null, string? email = null) => new(
        name, null, EmployeeGender.Male, birth, "OM", null, null, email, null, null, null, null, null, null, null, null,
        hire ?? new DateOnly(2024, 1, 1), null, EmploymentType.FullTime, null, null, null, null, true, null);

    private static PayrollInput Input(
        decimal basic = 500m, decimal housing = 100m, decimal transport = 50m, decimal other = 0m, bool social = true, decimal entitled = 30m,
        decimal absent = 0m, decimal unpaid = 0m, int overtime = 0, decimal additions = 0m, decimal deductions = 0m, decimal loan = 0m) =>
        new(Money.Of(basic), Money.Of(housing), Money.Of(transport), Money.Of(other), social, entitled, absent, unpaid, overtime, Money.Of(additions), Money.Of(deductions), Money.Of(loan));

    [Fact]
    public void A_full_month_for_an_Omani_takes_the_social_insurance_share()
    {
        var figures = PayrollCalculator.Calculate(Input(), Settings);

        figures.Gross.Amount.ShouldBe(650m);
        figures.SocialEmployee.Amount.ShouldBe(45.5m);   // 7% of 650
        figures.SocialEmployer.Amount.ShouldBe(74.75m);  // 11.5% of 650
        figures.Net.Amount.ShouldBe(604.5m);
    }

    [Fact]
    public void Social_insurance_stops_at_the_cap_and_is_skipped_when_it_does_not_apply()
    {
        PayrollCalculator.Calculate(Input(basic: 5000m, housing: 0m, transport: 0m), Settings).SocialEmployee.Amount.ShouldBe(210m); // 7% of the 3,000 cap
        PayrollCalculator.Calculate(Input(social: false), Settings).Net.Amount.ShouldBe(650m);
    }

    [Fact]
    public void Absent_and_unpaid_days_cost_a_thirtieth_of_the_wage_each()
    {
        var figures = PayrollCalculator.Calculate(Input(absent: 1m, unpaid: 1m), Settings);

        figures.Absence.Amount.ShouldBe(43.333m);
        figures.Net.Amount.ShouldBe(650m - 43.333m - 45.5m);
    }

    [Fact]
    public void Overtime_is_paid_on_the_basic_hour_with_the_overtime_rate()
    {
        var figures = PayrollCalculator.Calculate(Input(overtime: 120), Settings);

        figures.Overtime.Amount.ShouldBe(5.208m); // 500 / 30 / 8 = 2.0833 per hour, 2 hours, x 1.25
        figures.Gross.Amount.ShouldBe(655.208m);
    }

    [Fact]
    public void A_loan_instalment_never_takes_more_than_the_pay_that_is_left()
    {
        PayrollCalculator.Calculate(Input(loan: 100m), Settings).Net.Amount.ShouldBe(504.5m);

        var capped = PayrollCalculator.Calculate(Input(loan: 1000m), Settings);
        capped.Loan.Amount.ShouldBe(604.5m);
        capped.Net.Amount.ShouldBe(0m);
    }

    [Fact]
    public void Bonuses_add_and_other_deductions_take_away()
    {
        var figures = PayrollCalculator.Calculate(Input(additions: 50m, deductions: 20m), Settings);

        figures.Gross.Amount.ShouldBe(700m);
        figures.OtherDeductions.Amount.ShouldBe(20m);
        figures.Net.Amount.ShouldBe(700m - 45.5m - 20m);
    }

    [Fact]
    public void A_joiner_is_paid_from_the_hire_day_and_a_leaver_to_the_last_day()
    {
        PayrollCalculator.EntitledDays(2026, 12, new DateOnly(2026, 12, 16), null, 30).ShouldBe(15m);
        PayrollCalculator.EntitledDays(2026, 12, new DateOnly(2020, 1, 1), new DateOnly(2026, 12, 10), 30).ShouldBe(10m);
        PayrollCalculator.EntitledDays(2026, 12, new DateOnly(2020, 1, 1), null, 30).ShouldBe(30m);
        PayrollCalculator.EntitledDays(2026, 12, new DateOnly(2027, 1, 5), null, 30).ShouldBe(0m);
        PayrollCalculator.EntitledDays(2026, 12, new DateOnly(2020, 1, 1), new DateOnly(2026, 11, 30), 30).ShouldBe(0m);

        var half = PayrollCalculator.Calculate(Input(entitled: 15m), Settings);
        half.Basic.Amount.ShouldBe(250m);
        half.Gross.Amount.ShouldBe(325m);
    }

    [Fact]
    public void End_of_service_pays_15_days_a_year_for_three_years_then_30()
    {
        var figures = EndOfService.Calculate(new DateOnly(2020, 1, 1), new DateOnly(2025, 12, 31), Money.Of(1000m), Money.Of(1200m), 10m, 30);

        figures.YearsOfService.ShouldBe(6.00m);
        figures.Gratuity.Amount.ShouldBe(4501.369m, 0.002m); // 3 x 15 days + 3.0014 x 30 days of 33.333
        figures.LeavePay.Amount.ShouldBe(400m);              // 10 days of 1,200 / 30
        figures.Total.Amount.ShouldBe(figures.Gratuity.Amount + 400m);
    }

    [Fact]
    public void Leave_days_skip_the_weekend_and_holidays_unless_the_type_counts_calendar_days()
    {
        var start = new DateOnly(2026, 1, 4); // a Sunday
        var end = new DateOnly(2026, 1, 10);
        var holidays = new HashSet<DateOnly> { new(2026, 1, 5) };

        LeaveCalendar.CountDays(start, end, Settings, new HashSet<DateOnly>(), calendarDays: false).ShouldBe(5m); // Sun-Thu; Friday and Saturday are the weekend
        LeaveCalendar.CountDays(start, end, Settings, holidays, calendarDays: false).ShouldBe(4m);
        LeaveCalendar.CountDays(start, end, Settings, holidays, calendarDays: true).ShouldBe(7m);
        LeaveCalendar.CountDays(end, start, Settings, holidays, calendarDays: false).ShouldBe(0m);
    }

    [Fact]
    public void A_leave_balance_covers_its_days_and_gives_them_back()
    {
        var balance = LeaveBalance.Open(Guid.NewGuid(), Guid.NewGuid(), 2026, 30m, 5m);

        balance.Remaining.ShouldBe(35m);
        balance.Use(36m).Error!.Message.ShouldBe("Errors.Hr.BalanceTooLow");
        balance.Use(10m).IsSuccess.ShouldBeTrue();
        balance.Remaining.ShouldBe(25m);
        balance.Restore(4m);
        balance.Remaining.ShouldBe(29m);
        balance.Adjust(20m, 0m).IsFailure.ShouldBeFalse();
        balance.Adjust(2m, 0m).IsFailure.ShouldBeTrue(); // less than the 6 days used
    }

    [Fact]
    public void A_leave_request_is_decided_once_and_only_an_approved_one_that_has_not_started_can_be_cancelled()
    {
        var today = new DateOnly(2026, 1, 1);
        var request = LeaveRequest.Create(Guid.NewGuid(), Guid.NewGuid(), new DateOnly(2026, 1, 11), new DateOnly(2026, 1, 12), 2m, null).Value;
        var user = Guid.NewGuid();

        request.Approve(user, DateTime.UtcNow, null, balanceTaken: true).IsSuccess.ShouldBeTrue();
        request.Approve(user, DateTime.UtcNow, null, balanceTaken: true).IsFailure.ShouldBeTrue();
        request.Reject(user, DateTime.UtcNow, null).IsFailure.ShouldBeTrue();
        request.Cancel(user, DateTime.UtcNow, new DateOnly(2026, 1, 11)).IsFailure.ShouldBeTrue(); // it has started
        request.Cancel(user, DateTime.UtcNow, today).IsSuccess.ShouldBeTrue();
        request.Status.ShouldBe(LeaveRequestStatus.Cancelled);
    }

    [Fact]
    public void A_leave_request_needs_working_days_and_an_end_after_the_start()
    {
        LeaveRequest.Create(Guid.NewGuid(), Guid.NewGuid(), new DateOnly(2026, 1, 10), new DateOnly(2026, 1, 9), 1m, null).IsFailure.ShouldBeTrue();
        LeaveRequest.Create(Guid.NewGuid(), Guid.NewGuid(), new DateOnly(2026, 1, 9), new DateOnly(2026, 1, 10), 0m, null).IsFailure.ShouldBeTrue();
    }

    [Fact]
    public void Attendance_works_out_late_and_overtime_minutes_from_the_shift()
    {
        var late = AttendanceRecord.Create(Guid.NewGuid(), new DateOnly(2026, 1, 4), AttendanceStatus.Present, new TimeOnly(8, 25), new TimeOnly(16, 25), null, Settings).Value;
        late.LateMinutes.ShouldBe(25);
        late.OvertimeMinutes.ShouldBe(0);

        var grace = AttendanceRecord.Create(Guid.NewGuid(), new DateOnly(2026, 1, 4), AttendanceStatus.Present, new TimeOnly(8, 10), null, null, Settings).Value;
        grace.LateMinutes.ShouldBe(0); // inside the grace period

        var overtime = AttendanceRecord.Create(Guid.NewGuid(), new DateOnly(2026, 1, 4), AttendanceStatus.Present, new TimeOnly(8, 0), new TimeOnly(18, 30), null, Settings).Value;
        overtime.OvertimeMinutes.ShouldBe(150);

        var absent = AttendanceRecord.Create(Guid.NewGuid(), new DateOnly(2026, 1, 4), AttendanceStatus.Absent, new TimeOnly(8, 0), new TimeOnly(16, 0), null, Settings).Value;
        absent.CheckIn.ShouldBeNull();
        absent.LateMinutes.ShouldBe(0);

        AttendanceRecord.Create(Guid.NewGuid(), new DateOnly(2026, 1, 4), AttendanceStatus.Present, new TimeOnly(9, 0), new TimeOnly(8, 0), null, Settings).IsFailure.ShouldBeTrue();
    }

    [Fact]
    public void An_employee_needs_a_name_and_a_birth_date_before_the_hire_date()
    {
        Employee.Create("EMP-0001", Details(name: " ")).IsFailure.ShouldBeTrue();
        Employee.Create("EMP-0001", Details(birth: new DateOnly(2025, 1, 1))).IsFailure.ShouldBeTrue();
        Employee.Create("EMP-0001", Details(email: "not-an-email")).IsFailure.ShouldBeTrue();

        var employee = Employee.Create("emp-0001", Details(birth: new DateOnly(1990, 5, 5))).Value;
        employee.EmployeeNumber.ShouldBe("EMP-0001");
        employee.IsActive.ShouldBeTrue();
    }

    [Fact]
    public void Salary_needs_a_basic_above_zero_and_a_leaver_cannot_leave_twice()
    {
        var employee = Employee.Create("EMP-0001", Details()).Value;

        employee.SetSalary(Money.Zero, Money.Zero, Money.Zero, Money.Zero).IsFailure.ShouldBeTrue();
        employee.SetSalary(Money.Of(500m), Money.Of(-1m), Money.Zero, Money.Zero).IsFailure.ShouldBeTrue();
        employee.SetSalary(Money.Of(500m), Money.Of(100m), Money.Of(50m), Money.Zero).IsSuccess.ShouldBeTrue();
        employee.FixedPay.Amount.ShouldBe(650m);

        employee.Terminate(new DateOnly(2023, 12, 31), null, Money.Zero).IsFailure.ShouldBeTrue(); // before the hire date
        employee.Terminate(new DateOnly(2025, 6, 30), "Resigned", Money.Of(1000m)).IsSuccess.ShouldBeTrue();
        employee.Terminate(new DateOnly(2025, 7, 1), null, Money.Zero).IsFailure.ShouldBeTrue();
        employee.Reinstate().IsSuccess.ShouldBeTrue();
        employee.TerminationDate.ShouldBeNull();
    }

    [Fact]
    public void A_payroll_run_is_approved_then_paid_in_that_order_and_only_a_draft_changes()
    {
        var employee = Employee.Create("EMP-0001", Details()).Value;
        employee.SetSalary(Money.Of(500m), Money.Of(100m), Money.Of(50m), Money.Zero);
        var input = Input();
        var line = PayrollLine.From(employee, input, PayrollCalculator.Calculate(input, Settings));
        var run = PayrollRun.Create(2026, 12, Guid.NewGuid()).Value;
        var user = Guid.NewGuid();

        run.Approve(user, DateTime.UtcNow).Error!.Message.ShouldBe("Errors.Hr.RunEmpty");
        run.SetLines([line]).IsSuccess.ShouldBeTrue();
        run.TotalNet.Amount.ShouldBe(604.5m);
        run.TotalEmployerSocial.Amount.ShouldBe(74.75m);
        run.MarkPaid(Guid.NewGuid(), Guid.NewGuid(), DateTime.UtcNow).IsFailure.ShouldBeTrue();

        run.Approve(user, DateTime.UtcNow).IsSuccess.ShouldBeTrue();
        run.CanDelete.ShouldBeFalse();
        run.SetLines([line]).IsFailure.ShouldBeTrue();
        run.MarkPaid(Guid.NewGuid(), Guid.NewGuid(), DateTime.UtcNow).IsSuccess.ShouldBeTrue();
        run.Status.ShouldBe(PayrollRunStatus.Paid);

        PayrollRun.Create(2026, 13, Guid.NewGuid()).IsFailure.ShouldBeTrue();
    }

    [Fact]
    public void A_loan_is_taken_back_by_instalments_from_its_first_month_and_settles_at_zero()
    {
        var loan = EmployeeLoan.Create(Guid.NewGuid(), Money.Of(250m), Money.Of(100m), 2027, 1, "Advance").Value;

        loan.DueIn(2026, 12).IsZero.ShouldBeTrue();
        loan.DueIn(2027, 1).Amount.ShouldBe(100m);
        loan.Deduct(Money.Of(100m));
        loan.Deduct(Money.Of(100m));
        loan.DueIn(2027, 3).Amount.ShouldBe(50m); // what is left
        loan.Deduct(Money.Of(50m));
        loan.Status.ShouldBe(LoanStatus.Settled);
        loan.Cancel().IsFailure.ShouldBeTrue();

        EmployeeLoan.Create(Guid.NewGuid(), Money.Of(100m), Money.Of(150m), 2027, 1, null).IsFailure.ShouldBeTrue(); // instalment above the loan
    }
}
