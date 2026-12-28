using Bmp.Application.Abstractions;
using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Finance;
using Bmp.Application.Hr;
using Bmp.Domain.Common;
using Microsoft.AspNetCore.Mvc;

namespace Bmp.Web.Pages.Hr.Payroll;

public sealed class DetailsModel(
    IPermissionService permissions,
    IHandler<GetPayrollRunQuery, Result<PayrollRunView>> get,
    IHandler<RebuildPayrollRunCommand, Result> rebuild,
    IHandler<DeletePayrollRunCommand, Result> delete,
    IHandler<ApprovePayrollRunCommand, Result> approve,
    IHandler<PayPayrollRunCommand, Result> pay,
    IHandler<ListFinancialAccountsQuery, Result<IReadOnlyList<FinancialAccountSummary>>> listAccounts,
    IHandler<ExportPayrollFileQuery, Result<Bmp.Application.Reports.ReportFile>> export) : BmpPageModel(permissions)
{
    public PayrollRunView? Run { get; private set; }

    public IReadOnlyList<FinancialAccountSummary> Accounts { get; private set; } = [];

    [BindProperty(SupportsGet = true)]
    public Guid Id { get; set; }

    [BindProperty]
    public Guid FinancialAccountId { get; set; }

    [BindProperty]
    public DateOnly? PayDate { get; set; }

    public async Task<IActionResult> OnGetAsync()
    {
        await LoadAsync();
        return Run is null ? NotFound() : Page();
    }

    /// <summary>The bank transfer list, the PASI statement or the register of an approved run, as a file.</summary>
    public async Task<IActionResult> OnGetExportAsync(PayrollFile kind)
    {
        await LoadAccessAsync();
        var result = await export.HandleAsync(new ExportPayrollFileQuery(Id, kind), Ct);
        if (result.IsSuccess)
        {
            return File(result.Value.Content, result.Value.ContentType, result.Value.FileName);
        }

        Show(result, string.Empty);
        await LoadAsync();
        return Run is null ? NotFound() : Page();
    }

    public Task<IActionResult> OnPostRebuildAsync() => ActAsync(async () => Show(await rebuild.HandleAsync(new RebuildPayrollRunCommand(Id), Ct), "Payroll rebuilt."));

    public Task<IActionResult> OnPostApproveAsync() => ActAsync(async () => Show(await approve.HandleAsync(new ApprovePayrollRunCommand(Id), Ct), "Payroll approved."));

    public Task<IActionResult> OnPostPayAsync() => ActAsync(async () => Show(await pay.HandleAsync(new PayPayrollRunCommand(Id, FinancialAccountId, PayDate), Ct), "Payroll paid and the expense was recorded."));

    public async Task<IActionResult> OnPostDeleteAsync()
    {
        await LoadAccessAsync();
        var result = await delete.HandleAsync(new DeletePayrollRunCommand(Id), Ct);
        if (result.IsSuccess)
        {
            return RedirectToPage("Index");
        }

        Show(result, string.Empty);
        await LoadAsync();
        return Run is null ? NotFound() : Page();
    }

    private async Task<IActionResult> ActAsync(Func<Task<bool>> action)
    {
        await LoadAccessAsync();
        await action();
        await LoadAsync();
        return Run is null ? NotFound() : Page();
    }

    private async Task LoadAsync()
    {
        await LoadAccessAsync();
        var run = await get.HandleAsync(new GetPayrollRunQuery(Id), Ct);
        Run = run.IsSuccess ? run.Value : null;
        if (Can(Bmp.Application.Authorization.Permissions.Payroll.Approve))
        {
            var accounts = await listAccounts.HandleAsync(new ListFinancialAccountsQuery(ActiveOnly: true), Ct);
            Accounts = accounts.IsSuccess ? accounts.Value : [];
        }
    }
}
