using Bmp.Application.Abstractions;
using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Authorization;
using Bmp.Application.Catalog;
using Bmp.Domain.Common;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Bmp.Web.Pages.Catalog;

public sealed class UnitsModel(
    IPermissionService permissions,
    IHandler<ListUnitsQuery, Result<IReadOnlyList<UnitView>>> list,
    IHandler<CreateUnitCommand, Result<Guid>> create,
    IHandler<SetUnitStatusCommand, Result> setStatus) : PageModel
{
    public IReadOnlyList<UnitView> Units { get; private set; } = [];

    public bool CanManage { get; private set; }

    public string? Message { get; private set; }

    public bool Failed { get; private set; }

    public List<string> Details { get; } = [];

    public Task OnGetAsync() => LoadAsync();

    public async Task<IActionResult> OnPostCreateAsync(string? code, string? name, string? nameAr, bool allowsFraction) =>
        await Done(await create.HandleAsync(new CreateUnitCommand(code ?? string.Empty, name ?? string.Empty, nameAr, allowsFraction), HttpContext.RequestAborted), "Unit created.");

    public async Task<IActionResult> OnPostStatusAsync(Guid id, bool active) =>
        await Done(await setStatus.HandleAsync(new SetUnitStatusCommand(id, active), HttpContext.RequestAborted), "Unit updated.");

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
        var units = await list.HandleAsync(new ListUnitsQuery(), HttpContext.RequestAborted);
        Units = units.IsSuccess ? units.Value : [];
    }
}
