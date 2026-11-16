using Bmp.Application.Abstractions;
using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Sales;
using Bmp.Domain.Common;
using Microsoft.AspNetCore.Mvc;

namespace Bmp.Web.Pages.Sales.Returns;

public sealed class DetailsModel(
    IPermissionService permissions,
    IHandler<GetSalesReturnQuery, Result<SalesReturnView>> get,
    IHandler<PostSalesReturnCommand, Result> post,
    IHandler<DeleteSalesReturnCommand, Result> delete) : BmpPageModel(permissions)
{
    public SalesReturnView? Return { get; private set; }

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
        Show(await post.HandleAsync(new PostSalesReturnCommand(Id), Ct), "Posted: the invoice was credited and restocked goods went back to the shelf.");
        await LoadAsync();
        return Return is null ? NotFound() : Page();
    }

    public async Task<IActionResult> OnPostDeleteAsync()
    {
        await LoadAccessAsync();
        var result = await delete.HandleAsync(new DeleteSalesReturnCommand(Id), Ct);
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
        var result = await get.HandleAsync(new GetSalesReturnQuery(Id), Ct);
        Return = result.IsSuccess ? result.Value : null;
    }
}
