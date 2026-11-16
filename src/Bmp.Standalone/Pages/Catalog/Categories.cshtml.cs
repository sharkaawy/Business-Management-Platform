using Bmp.Application.Abstractions;
using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Authorization;
using Bmp.Application.Catalog;
using Bmp.Domain.Common;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Bmp.Web.Pages.Catalog;

public sealed class CategoriesModel(
    IPermissionService permissions,
    IHandler<ListCategoriesQuery, Result<IReadOnlyList<CategoryView>>> list,
    IHandler<CreateCategoryCommand, Result<Guid>> create,
    IHandler<UpdateCategoryCommand, Result> update,
    IHandler<SetCategoryStatusCommand, Result> setStatus) : PageModel
{
    public IReadOnlyList<CategoryView> Categories { get; private set; } = [];

    public bool CanManage { get; private set; }

    public string? Message { get; private set; }

    public bool Failed { get; private set; }

    public List<string> Details { get; } = [];

    public Task OnGetAsync() => LoadAsync();

    public async Task<IActionResult> OnPostCreateAsync(Guid? parentId, string? code, string? name, string? nameAr) =>
        await Done(await create.HandleAsync(new CreateCategoryCommand(parentId, code, name ?? string.Empty, nameAr), HttpContext.RequestAborted), "Category created.");

    public async Task<IActionResult> OnPostMoveAsync(Guid id, Guid? parentId, string? name, string? nameAr) =>
        await Done(await update.HandleAsync(new UpdateCategoryCommand(id, name ?? string.Empty, nameAr, parentId), HttpContext.RequestAborted), "Category updated.");

    public async Task<IActionResult> OnPostStatusAsync(Guid id, bool active) =>
        await Done(await setStatus.HandleAsync(new SetCategoryStatusCommand(id, active), HttpContext.RequestAborted), "Category updated.");

    private async Task<IActionResult> Done(Result result, string success)
    {
        Failed = result.IsFailure;
        Message = result.IsFailure ? result.Error.Message : success;
        if (result.IsFailure)
        {
            Details.AddRange(result.Error.Details?.SelectMany(d => d.Value) ?? []);
        }

        await LoadAsync();
        return Page();
    }

    private async Task LoadAsync()
    {
        CanManage = (await permissions.GetAccessAsync(HttpContext.RequestAborted))?.Has(Permissions.Products.Manage) == true;
        var categories = await list.HandleAsync(new ListCategoriesQuery(), HttpContext.RequestAborted);
        Categories = categories.IsSuccess ? categories.Value : [];
    }
}
