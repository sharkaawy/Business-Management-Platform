using Bmp.Application.Abstractions;
using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Authorization;
using Bmp.Application.Hr;
using Bmp.Domain.Common;
using Microsoft.AspNetCore.Mvc;

namespace Bmp.Web.Pages.Hr.Structure;

public sealed class IndexModel(
    IPermissionService permissions,
    IHandler<ListDepartmentsQuery, Result<IReadOnlyList<HrLookupView>>> listDepartments,
    IHandler<CreateDepartmentCommand, Result<Guid>> createDepartment,
    IHandler<UpdateDepartmentCommand, Result> updateDepartment,
    IHandler<SetDepartmentStatusCommand, Result> departmentStatus,
    IHandler<ListPositionsQuery, Result<IReadOnlyList<HrLookupView>>> listPositions,
    IHandler<CreatePositionCommand, Result<Guid>> createPosition,
    IHandler<UpdatePositionCommand, Result> updatePosition,
    IHandler<SetPositionStatusCommand, Result> positionStatus) : BmpPageModel(permissions)
{
    public IReadOnlyList<HrLookupView> Departments { get; private set; } = [];

    public IReadOnlyList<HrLookupView> Positions { get; private set; } = [];

    [BindProperty]
    public Guid TargetId { get; set; }

    [BindProperty]
    public string? Code { get; set; }

    [BindProperty]
    public string? Name { get; set; }

    [BindProperty]
    public string? NameAr { get; set; }

    [BindProperty]
    public bool Active { get; set; }

    public async Task OnGetAsync() => await LoadAsync();

    public Task<IActionResult> OnPostAddDepartmentAsync() => ActAsync(async () => Show(await createDepartment.HandleAsync(new CreateDepartmentCommand(Code ?? "", Name ?? "", NameAr), Ct), "Department saved."));

    public Task<IActionResult> OnPostEditDepartmentAsync() => ActAsync(async () => Show(await updateDepartment.HandleAsync(new UpdateDepartmentCommand(TargetId, Name ?? "", NameAr), Ct), "Department saved."));

    public Task<IActionResult> OnPostDepartmentStatusAsync() => ActAsync(async () => Show(await departmentStatus.HandleAsync(new SetDepartmentStatusCommand(TargetId, Active), Ct), "Department saved."));

    public Task<IActionResult> OnPostAddPositionAsync() => ActAsync(async () => Show(await createPosition.HandleAsync(new CreatePositionCommand(Code ?? "", Name ?? "", NameAr), Ct), "Position saved."));

    public Task<IActionResult> OnPostEditPositionAsync() => ActAsync(async () => Show(await updatePosition.HandleAsync(new UpdatePositionCommand(TargetId, Name ?? "", NameAr), Ct), "Position saved."));

    public Task<IActionResult> OnPostPositionStatusAsync() => ActAsync(async () => Show(await positionStatus.HandleAsync(new SetPositionStatusCommand(TargetId, Active), Ct), "Position saved."));

    private async Task<IActionResult> ActAsync(Func<Task<bool>> action)
    {
        await LoadAccessAsync();
        if (await action())
        {
            ModelState.Clear();
            Code = Name = NameAr = null;
        }

        await LoadAsync();
        return Page();
    }

    private async Task LoadAsync()
    {
        await LoadAccessAsync();
        var departments = await listDepartments.HandleAsync(new ListDepartmentsQuery(), Ct);
        Departments = departments.IsSuccess ? departments.Value : [];
        var positions = await listPositions.HandleAsync(new ListPositionsQuery(), Ct);
        Positions = positions.IsSuccess ? positions.Value : [];
    }

    public bool CanManage => Can(Permissions.Employees.Manage);
}
