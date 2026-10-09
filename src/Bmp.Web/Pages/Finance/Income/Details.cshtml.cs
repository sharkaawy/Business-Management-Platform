using Bmp.Application.Abstractions;
using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Finance;
using Bmp.Domain.Common;
using Microsoft.AspNetCore.Mvc;

namespace Bmp.Web.Pages.Finance.Income;

public sealed class DetailsModel(
    IPermissionService permissions,
    IHandler<GetIncomeQuery, Result<CashDocumentView>> get,
    IHandler<PostIncomeCommand, Result> post,
    IHandler<VoidIncomeCommand, Result> voidIncome,
    IHandler<DeleteIncomeCommand, Result> delete) : BmpPageModel(permissions)
{
    public CashDocumentView? Income { get; private set; }

    [BindProperty(SupportsGet = true)]
    public Guid Id { get; set; }

    [BindProperty]
    public string? Reason { get; set; }

    public async Task<IActionResult> OnGetAsync()
    {
        await LoadAsync();
        return Income is null ? NotFound() : Page();
    }

    public async Task<IActionResult> OnPostPostAsync() => await ActAsync(await post.HandleAsync(new PostIncomeCommand(Id), Ct), "Income posted.");

    public async Task<IActionResult> OnPostVoidAsync() => await ActAsync(await voidIncome.HandleAsync(new VoidIncomeCommand(Id, Reason), Ct), "Income voided.");

    public async Task<IActionResult> OnPostDeleteAsync()
    {
        await LoadAccessAsync();
        var result = await delete.HandleAsync(new DeleteIncomeCommand(Id), Ct);
        return result.IsSuccess ? RedirectToPage("Index") : await ActAsync(result, string.Empty);
    }

    private async Task<IActionResult> ActAsync(Result result, string success)
    {
        await LoadAccessAsync();
        Show(result, success);
        await LoadAsync();
        return Income is null ? NotFound() : Page();
    }

    private async Task LoadAsync()
    {
        await LoadAccessAsync();
        var result = await get.HandleAsync(new GetIncomeQuery(Id), Ct);
        Income = result.IsSuccess ? result.Value : null;
    }
}
