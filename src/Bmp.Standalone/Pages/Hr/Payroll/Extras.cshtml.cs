using Bmp.Application.Abstractions;
using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Authorization;
using Bmp.Application.Hr;
using Bmp.Domain.Common;
using Bmp.Domain.Hr;
using Microsoft.AspNetCore.Mvc;

namespace Bmp.Web.Pages.Hr.Payroll;

/// <summary>Everything that is added to or taken from a month's pay besides the salary: loans, and one-off bonuses and deductions.</summary>
public sealed class ExtrasModel(
    IPermissionService permissions,
    IClock clock,
    IHandler<ListLoansQuery, Result<IReadOnlyList<LoanView>>> listLoans,
    IHandler<CreateLoanCommand, Result<Guid>> createLoan,
    IHandler<CancelLoanCommand, Result> cancelLoan,
    IHandler<ListPayrollAdjustmentsQuery, Result<IReadOnlyList<PayrollAdjustmentView>>> listAdjustments,
    IHandler<CreatePayrollAdjustmentCommand, Result<Guid>> createAdjustment,
    IHandler<DeletePayrollAdjustmentCommand, Result> deleteAdjustment,
    IHandler<ListEmployeesQuery, Result<IReadOnlyList<EmployeeListItem>>> listEmployees) : BmpPageModel(permissions)
{
    public IReadOnlyList<LoanView> Loans { get; private set; } = [];

    public IReadOnlyList<PayrollAdjustmentView> Adjustments { get; private set; } = [];

    public IReadOnlyList<EmployeeListItem> Employees { get; private set; } = [];

    public DateOnly Today { get; private set; }

    public bool CanManage => Can(Permissions.Payroll.Manage);

    [BindProperty]
    public Guid TargetId { get; set; }

    [BindProperty]
    public Guid EmployeeId { get; set; }

    [BindProperty]
    public decimal Principal { get; set; }

    [BindProperty]
    public decimal Installment { get; set; }

    [BindProperty]
    public int Year { get; set; }

    [BindProperty]
    public int Month { get; set; }

    [BindProperty]
    public string? Reason { get; set; }

    [BindProperty]
    public PayrollAdjustmentKind Kind { get; set; }

    [BindProperty]
    public decimal Amount { get; set; }

    [BindProperty]
    public string? Description { get; set; }

    public async Task OnGetAsync() => await LoadAsync();

    public Task<IActionResult> OnPostAddLoanAsync() => ActAsync(async () => Show(
        await createLoan.HandleAsync(new CreateLoanCommand(EmployeeId, Principal, Installment, Year, Month, Reason), Ct), "Loan saved."));

    public Task<IActionResult> OnPostCancelLoanAsync() => ActAsync(async () => Show(await cancelLoan.HandleAsync(new CancelLoanCommand(TargetId), Ct), "Loan cancelled."));

    public Task<IActionResult> OnPostAddAdjustmentAsync() => ActAsync(async () => Show(
        await createAdjustment.HandleAsync(new CreatePayrollAdjustmentCommand(EmployeeId, Year, Month, Kind, Amount, Description ?? ""), Ct), "Adjustment saved."));

    public Task<IActionResult> OnPostDeleteAdjustmentAsync() => ActAsync(async () => Show(await deleteAdjustment.HandleAsync(new DeletePayrollAdjustmentCommand(TargetId), Ct), "Adjustment deleted."));

    private async Task<IActionResult> ActAsync(Func<Task<bool>> action)
    {
        await LoadAccessAsync();
        await action();
        await LoadAsync();
        return Page();
    }

    private async Task LoadAsync()
    {
        await LoadAccessAsync();
        Today = DateOnly.FromDateTime(clock.UtcNow.UtcDateTime);
        if (Year == 0)
        {
            Year = Today.Year;
            Month = Today.Month;
        }

        var loans = await listLoans.HandleAsync(new ListLoansQuery(), Ct);
        Loans = loans.IsSuccess ? loans.Value : [];
        var adjustments = await listAdjustments.HandleAsync(new ListPayrollAdjustmentsQuery(), Ct);
        Adjustments = adjustments.IsSuccess ? adjustments.Value : [];
        if (CanManage)
        {
            var employees = await listEmployees.HandleAsync(new ListEmployeesQuery(EmployeeStatus.Active), Ct);
            Employees = employees.IsSuccess ? employees.Value : [];
        }
    }
}
