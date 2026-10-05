using Bmp.Application.Abstractions;
using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Authorization;
using Bmp.Application.Roles;
using Bmp.Domain.Common;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Bmp.Web.Pages.Roles;

public sealed class EditModel(
    IPermissionService permissions,
    IHandler<GetRoleQuery, Result<RoleDetail>> get,
    IHandler<CreateRoleCommand, Result<Guid>> create,
    IHandler<UpdateRoleCommand, Result> update) : PageModel
{
    public bool IsNew { get; private set; } = true;

    public bool Locked { get; private set; }

    public bool CanManage { get; private set; }

    public string Code { get; private set; } = string.Empty;

    public string Name { get; private set; } = string.Empty;

    public string? NameAr { get; private set; }

    public string? MaxDiscount { get; private set; }

    public HashSet<string> Granted { get; private set; } = [];

    public string? Error { get; private set; }

    public List<string> Details { get; } = [];

    public IReadOnlyList<ModuleGroup> Catalogue { get; private set; } = [];

    public async Task<IActionResult> OnGetAsync(Guid? id)
    {
        await LoadCatalogueAsync();
        if (id is null)
        {
            return Page();
        }

        var role = await get.HandleAsync(new GetRoleQuery(id.Value), HttpContext.RequestAborted);
        if (role.IsFailure)
        {
            return NotFound();
        }

        IsNew = false;
        Locked = role.Value.Role.SystemRoleKey == SystemRoles.Owner;
        Code = role.Value.Role.Code;
        Name = role.Value.Role.Name;
        NameAr = role.Value.Role.NameAr;
        MaxDiscount = role.Value.Role.MaxDiscountPercent?.ToString(System.Globalization.CultureInfo.InvariantCulture);
        Granted = [.. role.Value.Permissions];
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(Guid? id, string code, string name, string? nameAr, string? maxDiscount, string[]? permissions)
    {
        decimal? discount = null;
        if (!string.IsNullOrWhiteSpace(maxDiscount))
        {
            if (!decimal.TryParse(maxDiscount, System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var parsed))
            {
                return await Fail(id, code, name, nameAr, maxDiscount, permissions, "Errors.Roles.DiscountRange");
            }

            discount = parsed;
        }

        Result result = id is null
            ? await create.HandleAsync(new CreateRoleCommand(code ?? string.Empty, name ?? string.Empty, nameAr, discount, permissions ?? []), HttpContext.RequestAborted)
            : await update.HandleAsync(new UpdateRoleCommand(id.Value, name ?? string.Empty, nameAr, discount, permissions ?? []), HttpContext.RequestAborted);

        if (result.IsSuccess)
        {
            return RedirectToPage("Index");
        }

        Details.AddRange(result.Error.Details?.SelectMany(d => d.Value) ?? []);
        return await Fail(id, code, name, nameAr, maxDiscount, permissions, result.Error.Message);
    }

    private async Task<IActionResult> Fail(Guid? id, string? code, string? name, string? nameAr, string? maxDiscount, string[]? permissions, string error)
    {
        await LoadCatalogueAsync();
        IsNew = id is null;
        Code = code ?? string.Empty;
        Name = name ?? string.Empty;
        NameAr = nameAr;
        MaxDiscount = maxDiscount;
        Granted = [.. permissions ?? []];
        Error = error;
        return Page();
    }

    private async Task LoadCatalogueAsync()
    {
        var access = await permissions.GetAccessAsync(HttpContext.RequestAborted);
        CanManage = access?.Has(Permissions.Roles.Manage) == true;
        Catalogue =
        [
            .. Permissions.All
                .GroupBy(p => p.ModuleCode)
                .Select(g => new ModuleGroup(g.Key, access?.HasModule(g.Key) == true, [.. g])),
        ];
    }

    public sealed record ModuleGroup(string Module, bool Enabled, IReadOnlyList<PermissionDefinition> Permissions);
}