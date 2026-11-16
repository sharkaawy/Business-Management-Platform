using Bmp.Application.Abstractions;
using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Authorization;
using Bmp.Application.Roles;
using Bmp.Domain.Common;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Bmp.Web.Pages.Roles;

public sealed class IndexModel(
    IPermissionService permissions,
    IHandler<ListRolesQuery, Result<IReadOnlyList<RoleView>>> list,
    IHandler<DeactivateRoleCommand, Result> deactivate,
    IHandler<ActivateRoleCommand, Result> activate) : PageModel
{
    public IReadOnlyList<RoleView> Roles { get; private set; } = [];

    public bool CanManage { get; private set; }

    public string? Message { get; private set; }

    public bool Failed { get; private set; }

    public Task OnGetAsync() => LoadAsync();

    public Task<IActionResult> OnPostDeactivateAsync(Guid id) => Run(ct => deactivate.HandleAsync(new DeactivateRoleCommand(id), ct), "Role deactivated.");

    public Task<IActionResult> OnPostActivateAsync(Guid id) => Run(ct => activate.HandleAsync(new ActivateRoleCommand(id), ct), "Role activated.");

    private async Task<IActionResult> Run(Func<CancellationToken, Task<Result>> action, string success)
    {
        var result = await action(HttpContext.RequestAborted);
        Failed = result.IsFailure;
        Message = result.IsFailure ? result.Error.Message : success;
        await LoadAsync();
        return Page();
    }

    private async Task LoadAsync()
    {
        CanManage = (await permissions.GetAccessAsync(HttpContext.RequestAborted))?.Has(Permissions.Roles.Manage) == true;
        var roles = await list.HandleAsync(new ListRolesQuery(), HttpContext.RequestAborted);
        Roles = roles.IsSuccess ? roles.Value : [];
    }
}