using Bmp.Application.Abstractions;
using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Purchasing;
using Bmp.Domain.Common;
using Microsoft.AspNetCore.Mvc;

namespace Bmp.Web.Pages.Purchasing.Returns;

public sealed class DetailsModel(
    IPermissionService permissions,
    IHandler<GetPurchaseReturnQuery, Result<PurchaseReturnView>> get,
    IHandler<PostPurchaseReturnCommand, Result> post,
    IHandler<DeletePurchaseReturnCommand, Result> delete) : BmpPageModel(permissions)
{
    public PurchaseReturnView? Return { get; private set; }

    [BindProperty(SupportsGet = true)]
    public Guid Id { get; set; }

    public async Task<IActionResult> OnGetAsync()
    {
        await LoadAsync();
        return Return is null ? NotFound() : Page();
    }

    public async Task<IActionResult> OnPostPostAsync()
    {
        await LoadAccessAsync();
        Show(await post.HandleAsync(new PostPurchaseReturnCommand(Id), Ct), "Posted: the goods left stock and the invoice was credited.");
        await LoadAsync();
        return Return is null ? NotFound() : Page();
    }

    public async Task<IActionResult> OnPostDeleteAsync()
    {
        await LoadAccessAsync();
        var result = await delete.HandleAsync(new DeletePurchaseReturnCommand(Id), Ct);
        if (result.IsSuccess)
        {
            return RedirectToPage("Index");
        }

        Show(result, string.Empty);
        await LoadAsync();
        return Return is null ? NotFound() : Page();
    }

    private async Task LoadAsync()
    {
        await LoadAccessAsync();
        var result = await get.HandleAsync(new GetPurchaseReturnQuery(Id), Ct);
        Return = result.IsSuccess ? result.Value : null;
    }
}
