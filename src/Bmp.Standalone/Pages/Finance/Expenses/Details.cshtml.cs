using Bmp.Application.Abstractions;
using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Finance;
using Bmp.Domain.Common;
using Microsoft.AspNetCore.Mvc;

namespace Bmp.Web.Pages.Finance.Expenses;

public sealed class DetailsModel(
    IPermissionService permissions,
    IHandler<GetExpenseQuery, Result<CashDocumentView>> get,
    IHandler<PostExpenseCommand, Result> post,
    IHandler<VoidExpenseCommand, Result> voidExpense,
    IHandler<DeleteExpenseCommand, Result> delete) : BmpPageModel(permissions)
{
    public CashDocumentView? Expense { get; private set; }

    [BindProperty(SupportsGet = true)]
    public Guid Id { get; set; }

    [BindProperty]
    public string? Reason { get; set; }

    public async Task<IActionResult> OnGetAsync()
    {
        await LoadAsync();
        return Expense is null ? NotFound() : Page();
    }

    public async Task<IActionResult> OnPostPostAsync() => await ActAsync(await post.HandleAsync(new PostExpenseCommand(Id), Ct), "Expense posted.");

    public async Task<IActionResult> OnPostVoidAsync() => await ActAsync(await voidExpense.HandleAsync(new VoidExpenseCommand(Id, Reason), Ct), "Expense voided.");

    public async Task<IActionResult> OnPostDeleteAsync()
    {
        await LoadAccessAsync();
        var result = await delete.HandleAsync(new DeleteExpenseCommand(Id), Ct);
        return result.IsSuccess ? RedirectToPage("Index") : await ActAsync(result, string.Empty);
    }

    private async Task<IActionResult> ActAsync(Result result, string success)
    {
        await LoadAccessAsync();
        Show(result, success);
        await LoadAsync();
        return Expense is null ? NotFound() : Page();
    }

    private async Task LoadAsync()
    {
        await LoadAccessAsync();
        var result = await get.HandleAsync(new GetExpenseQuery(Id), Ct);
        Expense = result.IsSuccess ? result.Value : null;
    }
}
