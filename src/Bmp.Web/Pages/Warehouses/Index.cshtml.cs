using Bmp.Application.Abstractions;
using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Authorization;
using Bmp.Application.Branches;
using Bmp.Domain.Common;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Bmp.Web.Pages.Warehouses;

public sealed class IndexModel(
    IPermissionService permissions,
    IHandler<ListWarehousesQuery, Result<IReadOnlyList<WarehouseView>>> list,
    IHandler<ListBranchesQuery, Result<IReadOnlyList<BranchView>>> listBranches,
    IHandler<CreateWarehouseCommand, Result<Guid>> create,
    IHandler<DeactivateWarehouseCommand, Result> deactivate,
    IHandler<ActivateWarehouseCommand, Result> activate,
    IHandler<AddLocationCommand, Result<Guid>> addLocation,
    IHandler<SetLocationStatusCommand, Result> setLocation) : PageModel
{
    public IReadOnlyList<WarehouseView> Warehouses { get; private set; } = [];

    public IReadOnlyList<BranchView> Branches { get; private set; } = [];

    public bool CanManage { get; private set; }

    public string? Message { get; private set; }

    public bool Failed { get; private set; }

    public List<string> Details { get; } = [];

    public Task OnGetAsync() => LoadAsync();

    public async Task<IActionResult> OnPostCreateAsync(Guid branchId, string? code, string? name) =>
        await Done(await create.HandleAsync(new CreateWarehouseCommand(branchId, code ?? string.Empty, name ?? string.Empty, null, null), HttpContext.RequestAborted), "Warehouse created.");

    public async Task<IActionResult> OnPostAddLocationAsync(Guid warehouseId, string? code, string? name) =>
        await Done(await addLocation.HandleAsync(new AddLocationCommand(warehouseId, code ?? string.Empty, name ?? string.Empty), HttpContext.RequestAborted), "Location added.");

    public async Task<IActionResult> OnPostLocationAsync(Guid warehouseId, Guid locationId, bool active) =>
        await Done(await setLocation.HandleAsync(new SetLocationStatusCommand(warehouseId, locationId, active), HttpContext.RequestAborted), "Location updated.");

    public async Task<IActionResult> OnPostDeactivateAsync(Guid id) =>
        await Done(await deactivate.HandleAsync(new DeactivateWarehouseCommand(id), HttpContext.RequestAborted), "Warehouse deactivated.");

    public async Task<IActionResult> OnPostActivateAsync(Guid id) =>
        await Done(await activate.HandleAsync(new ActivateWarehouseCommand(id), HttpContext.RequestAborted), "Warehouse activated.");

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
        CanManage = (await permissions.GetAccessAsync(HttpContext.RequestAborted))?.Has(Permissions.Warehouses.Manage) == true;
        var warehouses = await list.HandleAsync(new ListWarehousesQuery(), HttpContext.RequestAborted);
        Warehouses = warehouses.IsSuccess ? warehouses.Value : [];
        var branches = await listBranches.HandleAsync(new ListBranchesQuery(), HttpContext.RequestAborted);
        Branches = branches.IsSuccess ? branches.Value : [];
    }
}