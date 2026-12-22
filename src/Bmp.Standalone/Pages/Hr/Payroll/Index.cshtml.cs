using Bmp.Application.Abstractions;
using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Authorization;
using Bmp.Application.Branches;
using Bmp.Application.Hr;
using Bmp.Domain.Common;
using Microsoft.AspNetCore.Mvc;

namespace Bmp.Web.Pages.Hr.Payroll;

public sealed class IndexModel(
    IPermissionService permissions,
    IClock clock,
    IHandler<ListPayrollRunsQuery, Result<IReadOnlyList<PayrollRunSummary>>> list,
    IHandler<ListBranchesQuery, Result<IReadOnlyList<BranchView>>> listBranches,
    IHandler<CreatePayrollRunCommand, Result<Guid>> create) : BmpPageModel(permissions)
{
    public IReadOnlyList<PayrollRunSummary> Items { get; private set; } = [];

    public IReadOnlyList<BranchView> Branches { get; private set; } = [];

    [BindProperty]
    public int Year { get; set; }

    [BindProperty]
    public int Month { get; set; }

    [BindProperty]
    public Guid? BranchId { get; set; }

    public async Task OnGetAsync() => await LoadAsync();

    public async Task<IActionResult> OnPostCreateAsync()
    {
        var result = await create.HandleAsync(new CreatePayrollRunCommand(Year, Month, BranchId), Ct);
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
        var now = clock.UtcNow;
        if (Year == 0)
        {
            // The month that is being paid is normally the one that just closed.
            var previous = now.AddMonths(-1);
            Year = previous.Year;
            Month = previous.Month;
        }

        var items = await list.HandleAsync(new ListPayrollRunsQuery(), Ct);
        Items = items.IsSuccess ? items.Value : [];
        var branches = await listBranches.HandleAsync(new ListBranchesQuery(), Ct);
        Branches = branches.IsSuccess ? branches.Value : [];
        BranchId ??= Branches.FirstOrDefault(b => b.IsMain)?.Id ?? Branches.FirstOrDefault()?.Id;
    }
}
