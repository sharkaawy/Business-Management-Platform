using Bmp.Application.Abstractions;
using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Authorization;
using Bmp.Application.Branches;
using Bmp.Application.Hr;
using Bmp.Domain.Common;
using Bmp.Domain.Hr;
using Microsoft.AspNetCore.Mvc;

namespace Bmp.Web.Pages.Hr.Employees;

public sealed class DetailsModel(
    IPermissionService permissions,
    IClock clock,
    IHandler<GetEmployeeQuery, Result<EmployeeView>> get,
    IHandler<UpdateEmployeeCommand, Result> update,
    IHandler<ListEmployeesQuery, Result<IReadOnlyList<EmployeeListItem>>> listEmployees,
    IHandler<ListDepartmentsQuery, Result<IReadOnlyList<HrLookupView>>> listDepartments,
    IHandler<ListPositionsQuery, Result<IReadOnlyList<HrLookupView>>> listPositions,
    IHandler<ListBranchesQuery, Result<IReadOnlyList<BranchView>>> listBranches,
    IHandler<GetEmployeeSalaryQuery, Result<EmployeeSalaryView>> getSalary,
    IHandler<SetEmployeeSalaryCommand, Result> setSalary,
    IHandler<TerminateEmployeeCommand, Result> terminate,
    IHandler<ReinstateEmployeeCommand, Result> reinstate,
    IHandler<LinkEmployeeUserCommand, Result> link,
    IHandler<ListHrMembersQuery, Result<IReadOnlyList<HrMemberView>>> listMembers,
    IHandler<GetEndOfServiceQuery, Result<EndOfServiceView>> endOfService,
    IHandler<ListEmployeeDocumentsQuery, Result<IReadOnlyList<EmployeeDocumentView>>> listDocuments,
    IHandler<AddEmployeeDocumentCommand, Result<Guid>> addDocument,
    IHandler<DeleteEmployeeDocumentCommand, Result> deleteDocument,
    IHandler<ListLeaveBalancesQuery, Result<IReadOnlyList<LeaveBalanceView>>> listBalances,
    IHandler<AdjustLeaveBalanceCommand, Result> adjustBalance,
    IHandler<ListLeaveRequestsQuery, Result<IReadOnlyList<LeaveRequestView>>> listRequests,
    IHandler<ListLoansQuery, Result<IReadOnlyList<LoanView>>> listLoans,
    IHandler<CreateLoanCommand, Result<Guid>> createLoan,
    IHandler<CancelLoanCommand, Result> cancelLoan) : BmpPageModel(permissions)
{
    public EmployeeView? Employee { get; private set; }

    public EmployeeFields? Fields { get; private set; }

    public EmployeeSalaryView? Salary { get; private set; }

    public EndOfServiceView? EndOfService { get; private set; }

    public IReadOnlyList<HrMemberView> Members { get; private set; } = [];

    public IReadOnlyList<EmployeeDocumentView> Documents { get; private set; } = [];

    public IReadOnlyList<LeaveBalanceView> Balances { get; private set; } = [];

    public IReadOnlyList<LeaveRequestView> Requests { get; private set; } = [];

    public IReadOnlyList<LoanView> Loans { get; private set; } = [];

    public int Year { get; private set; }

    public DateOnly Today { get; private set; }

    /// <summary>The tab that stays open after a post.</summary>
    [BindProperty(SupportsGet = true)]
    public string? Tab { get; set; }

    [BindProperty(SupportsGet = true)]
    public Guid Id { get; set; }

    [BindProperty]
    public EmployeeForm Form { get; set; } = new();

    [BindProperty]
    public decimal Basic { get; set; }

    [BindProperty]
    public decimal Housing { get; set; }

    [BindProperty]
    public decimal Transport { get; set; }

    [BindProperty]
    public decimal OtherAllowance { get; set; }

    [BindProperty]
    public DateOnly? EndDate { get; set; }

    [BindProperty]
    public string? Reason { get; set; }

    [BindProperty]
    public Guid? UserId { get; set; }

    [BindProperty]
    public HrDocumentType DocumentType { get; set; }

    [BindProperty]
    public string? DocumentNumber { get; set; }

    [BindProperty]
    public DateOnly? IssueDate { get; set; }

    [BindProperty]
    public DateOnly? ExpiryDate { get; set; }

    [BindProperty]
    public string? DocumentNotes { get; set; }

    [BindProperty]
    public Guid TargetId { get; set; }

    [BindProperty]
    public int BalanceYear { get; set; }

    [BindProperty]
    public decimal Entitled { get; set; }

    [BindProperty]
    public decimal CarriedOver { get; set; }

    [BindProperty]
    public decimal LoanPrincipal { get; set; }

    [BindProperty]
    public decimal LoanInstallment { get; set; }

    [BindProperty]
    public int LoanYear { get; set; }

    [BindProperty]
    public int LoanMonth { get; set; }

    public async Task<IActionResult> OnGetAsync()
    {
        await LoadAsync(fillForm: true);
        return Employee is null ? NotFound() : Page();
    }

    public async Task<IActionResult> OnPostSaveAsync()
    {
        await LoadAccessAsync();
        var ok = Show(await update.HandleAsync(new UpdateEmployeeCommand(Id, Form.ToDetails()), Ct), "Employee saved.");
        Tab = "profile";
        return await ReloadAsync(fillForm: ok);
    }

    public async Task<IActionResult> OnPostSalaryAsync()
    {
        await LoadAccessAsync();
        Show(await setSalary.HandleAsync(new SetEmployeeSalaryCommand(Id, Basic, Housing, Transport, OtherAllowance), Ct), "Salary saved.");
        Tab = "salary";
        return await ReloadAsync();
    }

    public async Task<IActionResult> OnPostTerminateAsync()
    {
        await LoadAccessAsync();
        var date = EndDate ?? DateOnly.FromDateTime(clock.UtcNow.UtcDateTime);
        Show(await terminate.HandleAsync(new TerminateEmployeeCommand(Id, date, Reason), Ct), "The employee's service was ended.");
        Tab = "job";
        return await ReloadAsync();
    }

    public async Task<IActionResult> OnPostReinstateAsync()
    {
        await LoadAccessAsync();
        Show(await reinstate.HandleAsync(new ReinstateEmployeeCommand(Id), Ct), "The employee is back on the active list.");
        Tab = "job";
        return await ReloadAsync();
    }

    public async Task<IActionResult> OnPostLinkAsync()
    {
        await LoadAccessAsync();
        Show(await link.HandleAsync(new LinkEmployeeUserCommand(Id, UserId), Ct), UserId is null ? "The sign-in account was unlinked." : "The sign-in account was linked.");
        Tab = "job";
        return await ReloadAsync();
    }

    public async Task<IActionResult> OnPostAddDocumentAsync()
    {
        await LoadAccessAsync();
        Show(await addDocument.HandleAsync(new AddEmployeeDocumentCommand(Id, DocumentType, DocumentNumber, IssueDate, ExpiryDate, DocumentNotes), Ct), "Document saved.");
        Tab = "documents";
        return await ReloadAsync();
    }

    public async Task<IActionResult> OnPostDeleteDocumentAsync()
    {
        await LoadAccessAsync();
        Show(await deleteDocument.HandleAsync(new DeleteEmployeeDocumentCommand(TargetId), Ct), "Document deleted.");
        Tab = "documents";
        return await ReloadAsync();
    }

    public async Task<IActionResult> OnPostBalanceAsync()
    {
        await LoadAccessAsync();
        Show(await adjustBalance.HandleAsync(new AdjustLeaveBalanceCommand(Id, TargetId, BalanceYear, Entitled, CarriedOver), Ct), "Leave balance saved.");
        Tab = "leave";
        return await ReloadAsync();
    }

    public async Task<IActionResult> OnPostAddLoanAsync()
    {
        await LoadAccessAsync();
        Show(await createLoan.HandleAsync(new CreateLoanCommand(Id, LoanPrincipal, LoanInstallment, LoanYear, LoanMonth, Reason), Ct), "Loan saved.");
        Tab = "salary";
        return await ReloadAsync();
    }

    public async Task<IActionResult> OnPostCancelLoanAsync()
    {
        await LoadAccessAsync();
        Show(await cancelLoan.HandleAsync(new CancelLoanCommand(TargetId), Ct), "Loan cancelled.");
        Tab = "salary";
        return await ReloadAsync();
    }

    private async Task<IActionResult> ReloadAsync(bool fillForm = true)
    {
        await LoadAsync(fillForm);
        return Employee is null ? NotFound() : Page();
    }

    private async Task LoadAsync(bool fillForm)
    {
        await LoadAccessAsync();
        Today = DateOnly.FromDateTime(clock.UtcNow.UtcDateTime);
        Year = Today.Year;
        var employee = await get.HandleAsync(new GetEmployeeQuery(Id), Ct);
        Employee = employee.IsSuccess ? employee.Value : null;
        if (Employee is null)
        {
            return;
        }

        if (fillForm)
        {
            Form = EmployeeForm.From(Employee.Details);
        }

        var employees = await listEmployees.HandleAsync(new ListEmployeesQuery(), Ct);
        var departments = await listDepartments.HandleAsync(new ListDepartmentsQuery(), Ct);
        var positions = await listPositions.HandleAsync(new ListPositionsQuery(), Ct);
        var branches = await listBranches.HandleAsync(new ListBranchesQuery(), Ct);
        Fields = new EmployeeFields(
            Form, departments.IsSuccess ? departments.Value : [], positions.IsSuccess ? positions.Value : [],
            employees.IsSuccess ? employees.Value : [], branches.IsSuccess ? branches.Value : [], Id);

        var documents = await listDocuments.HandleAsync(new ListEmployeeDocumentsQuery(Id), Ct);
        Documents = documents.IsSuccess ? documents.Value : [];

        if (Can(Permissions.Employees.Manage))
        {
            var members = await listMembers.HandleAsync(new ListHrMembersQuery(), Ct);
            Members = members.IsSuccess ? members.Value : [];
        }

        if (Can(Permissions.Leaves.View))
        {
            var balances = await listBalances.HandleAsync(new ListLeaveBalancesQuery(Id, Year), Ct);
            Balances = balances.IsSuccess ? balances.Value : [];
            var requests = await listRequests.HandleAsync(new ListLeaveRequestsQuery(EmployeeId: Id), Ct);
            Requests = requests.IsSuccess ? requests.Value : [];
        }

        if (Can(Permissions.Payroll.View))
        {
            var salary = await getSalary.HandleAsync(new GetEmployeeSalaryQuery(Id), Ct);
            Salary = salary.IsSuccess ? salary.Value : null;
            var loans = await listLoans.HandleAsync(new ListLoansQuery(Id), Ct);
            Loans = loans.IsSuccess ? loans.Value : [];
            var eos = await endOfService.HandleAsync(new GetEndOfServiceQuery(Id), Ct);
            EndOfService = eos.IsSuccess ? eos.Value : null;
        }
    }
}
