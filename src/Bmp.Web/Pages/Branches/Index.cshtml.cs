using Bmp.Application.Abstractions;
using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Authorization;
using Bmp.Application.Branches;
using Bmp.Domain.Common;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Bmp.Web.Pages.Branches;

public sealed class IndexModel(
    IPermissionService permissions,
    IHandler<ListBranchesQuery, Result<IReadOnlyList<BranchView>>> list,
    IHandler<CreateBranchCommand, Result<Guid>> create,
    IHandler<DeactivateBranchCommand, Result> deactivate,
    IHandler<ActivateBranchCommand, Result> activate,
    IHandler<SetMainBranchCommand, Result> setMain) : PageModel
{
    public IReadOnlyList<BranchView> Branches { get; private set; } = [];

    public bool CanManage { get; private set; }

    public string? Message { get; private set; }

    public bool Failed { get; private set; }

    public List<string> Details { get; } = [];

    public Task OnGetAsync() => LoadAsync();

    public async Task<IActionResult> OnPostCreateAsync(string? code, string? name, string? nameAr, string? city) =>
        await Done(await create.HandleAsync(new CreateBranchCommand(code ?? string.Empty, name ?? string.Empty, nameAr, null, null, city), HttpContext.RequestAborted), "Branch created.");

    public async Task<IActionResult> OnPostDeactivateAsync(Guid id) =>
        await Done(await deactivate.HandleAsync(new DeactivateBranchCommand(id), HttpContext.RequestAborted), "Branch deactivated.");

    public async Task<IActionResult> OnPostActivateAsync(Guid id) =>
        await Done(await activate.HandleAsync(new ActivateBranchCommand(id), HttpContext.RequestAborted), "Branch activated.");

    public async Task<IActionResult> OnPostMainAsync(Guid id) =>
        await Done(await setMain.HandleAsync(new SetMainBranchCommand(id), HttpContext.RequestAborted), "Main branch changed.");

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
        CanManage = (await permissions.GetAccessAsync(HttpContext.RequestAborted))?.Has(Permissions.Branches.Manage) == true;
        var branches = await list.HandleAsync(new ListBranchesQuery(), HttpContext.RequestAborted);
        Branches = branches.IsSuccess ? branches.Value : [];
    }
}