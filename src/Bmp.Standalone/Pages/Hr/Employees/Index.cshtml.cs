using Bmp.Application.Abstractions;
using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Branches;
using Bmp.Application.Hr;
using Bmp.Domain.Common;
using Bmp.Domain.Hr;
using Microsoft.AspNetCore.Mvc;

namespace Bmp.Web.Pages.Hr.Employees;

public sealed class IndexModel(
    IPermissionService permissions,
    IClock clock,
    IHandler<ListEmployeesQuery, Result<IReadOnlyList<EmployeeListItem>>> list,
    IHandler<ListDepartmentsQuery, Result<IReadOnlyList<HrLookupView>>> listDepartments,
    IHandler<ListPositionsQuery, Result<IReadOnlyList<HrLookupView>>> listPositions,
    IHandler<ListBranchesQuery, Result<IReadOnlyList<BranchView>>> listBranches,
    IHandler<CreateEmployeeCommand, Result<Guid>> create) : BmpPageModel(permissions)
{
    public IReadOnlyList<EmployeeListItem> Items { get; private set; } = [];

    public IReadOnlyList<HrLookupView> Departments { get; private set; } = [];

    public IReadOnlyList<HrLookupView> Positions { get; private set; } = [];

    public IReadOnlyList<BranchView> Branches { get; private set; } = [];

    [BindProperty(SupportsGet = true)]
    public EmployeeStatus? Status { get; set; } = EmployeeStatus.Active;

    [BindProperty(SupportsGet = true)]
    public Guid? DepartmentId { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? Search { get; set; }

    [BindProperty]
    public EmployeeForm Form { get; set; } = new();

    public bool ShowAll { get; private set; }

    public async Task OnGetAsync()
    {
        // "All" is the empty choice of the status filter; without a query string the page lists the people who work here.
        ShowAll = Request.Query.ContainsKey("status") && string.IsNullOrEmpty(Request.Query["status"]);
        if (ShowAll)
        {
            Status = null;
        }

        Form.HireDate = DateOnly.FromDateTime(clock.UtcNow.UtcDateTime);
        await LoadAsync();
    }

    public async Task<IActionResult> OnPostCreateAsync()
    {
        var result = await create.HandleAsync(new CreateEmployeeCommand(Form.ToDetails()), Ct);
        if (result.IsSuccess)
        {
            return RedirectToPage("Details", new { id = result.Value });
        }

        Show(result, string.Empty);
        await LoadAsync();
        return Page();
    }

    private async Task LoadAsync()
    {
        await LoadAccessAsync();
        var items = await list.HandleAsync(new ListEmployeesQuery(Status, DepartmentId, Search), Ct);
        Items = items.IsSuccess ? items.Value : [];
        var departments = await listDepartments.HandleAsync(new ListDepartmentsQuery(), Ct);
        Departments = departments.IsSuccess ? departments.Value : [];
        var positions = await listPositions.HandleAsync(new ListPositionsQuery(), Ct);
        Positions = positions.IsSuccess ? positions.Value : [];
        var branches = await listBranches.HandleAsync(new ListBranchesQuery(), Ct);
        Branches = branches.IsSuccess ? branches.Value : [];
    }
}
