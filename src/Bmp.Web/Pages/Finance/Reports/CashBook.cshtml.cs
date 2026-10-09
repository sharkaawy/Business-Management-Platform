using Bmp.Application.Abstractions;
using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Finance;
using Bmp.Domain.Common;
using Microsoft.AspNetCore.Mvc;

namespace Bmp.Web.Pages.Finance.Reports;

public sealed class CashBookModel(
    IPermissionService permissions,
    IHandler<ListFinancialAccountsQuery, Result<IReadOnlyList<FinancialAccountSummary>>> listAccounts,
    IHandler<CashBookQuery, Result<CashBookReport>> cashBook,
    IHandler<Bmp.Application.Reports.ExportReportQuery, Result<Bmp.Application.Reports.ReportFile>> export,
    IClock clock) : BmpPageModel(permissions)
{
    public IReadOnlyList<FinancialAccountSummary> Accounts { get; private set; } = [];

    public CashBookReport? Report { get; private set; }

    [BindProperty(SupportsGet = true)]
    public Guid? AccountId { get; set; }

    [BindProperty(SupportsGet = true)]
    public DateOnly? From { get; set; }

    [BindProperty(SupportsGet = true)]
    public DateOnly? To { get; set; }

    public async Task<IActionResult> OnGetExportAsync()
    {
        await LoadAccessAsync();
        var today = DateOnly.FromDateTime(clock.UtcNow.UtcDateTime);
        var result = await export.HandleAsync(
            new Bmp.Application.Reports.ExportReportQuery(Bmp.Application.Reports.ExportedReport.CashBook, From ?? new DateOnly(today.Year, today.Month, 1), To ?? today, AccountId: AccountId), Ct);
        if (result.IsSuccess)
        {
            return File(result.Value.Content, result.Value.ContentType, result.Value.FileName);
        }

        Show(result, string.Empty);
        return RedirectToPage(new { accountId = AccountId, from = From, to = To });
    }

    public async Task OnGetAsync()
    {
        await LoadAccessAsync();
        var accounts = await listAccounts.HandleAsync(new ListFinancialAccountsQuery(), Ct);
        Accounts = accounts.IsSuccess ? accounts.Value : [];

        var today = DateOnly.FromDateTime(clock.UtcNow.UtcDateTime);
        From ??= new DateOnly(today.Year, today.Month, 1);
        To ??= today;
        if (AccountId is not { } id)
        {
            return;
        }

        var result = await cashBook.HandleAsync(new CashBookQuery(id, From.Value, To.Value), Ct);
        if (result.IsSuccess)
        {
            Report = result.Value;
        }
        else
        {
            Show(result, string.Empty);
        }
    }
}
