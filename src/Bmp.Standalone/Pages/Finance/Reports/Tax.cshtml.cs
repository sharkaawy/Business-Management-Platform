using Bmp.Application.Abstractions;
using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Branches;
using Bmp.Application.Reports;
using Bmp.Domain.Common;
using Microsoft.AspNetCore.Mvc;

namespace Bmp.Web.Pages.Finance.Reports;

public sealed class TaxModel(
    IPermissionService permissions,
    IHandler<TaxReportQuery, Result<TaxReport>> tax,
    IHandler<ListBranchesQuery, Result<IReadOnlyList<BranchView>>> listBranches,
    IHandler<ExportReportQuery, Result<ReportFile>> export,
    IClock clock) : BmpPageModel(permissions)
{
    public TaxReport? Report { get; private set; }

    public IReadOnlyList<BranchView> Branches { get; private set; } = [];

    [BindProperty(SupportsGet = true)]
    public DateOnly? From { get; set; }

    [BindProperty(SupportsGet = true)]
    public DateOnly? To { get; set; }

    [BindProperty(SupportsGet = true)]
    public Guid? BranchId { get; set; }

    public async Task OnGetAsync()
    {
        await PrepareAsync();
        var result = await tax.HandleAsync(new TaxReportQuery(From!.Value, To!.Value, BranchId), Ct);
        if (result.IsSuccess)
        {
            Report = result.Value;
        }
        else
        {
            Show(result, string.Empty);
        }
    }

    /// <summary>Excel export of the same report (plan 9). It needs <c>Reports.Export</c> as well as the tax permission.</summary>
    public async Task<IActionResult> OnGetExportAsync()
    {
        await PrepareAsync();
        var result = await export.HandleAsync(new ExportReportQuery(ExportedReport.Tax, From, To, BranchId), Ct);
        if (result.IsSuccess)
        {
            return File(result.Value.Content, result.Value.ContentType, result.Value.FileName);
        }

        Show(result, string.Empty);
        return Page();
    }

    private async Task PrepareAsync()
    {
        await LoadAccessAsync();
        var today = DateOnly.FromDateTime(clock.UtcNow.UtcDateTime);
        From ??= new DateOnly(today.Year, today.Month, 1);
        To ??= today;
        var branches = await listBranches.HandleAsync(new ListBranchesQuery(), Ct);
        Branches = branches.IsSuccess ? branches.Value : [];
    }
}
