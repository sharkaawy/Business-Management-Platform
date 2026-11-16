using Bmp.Application.Abstractions;
using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Authorization;
using Bmp.Application.Catalog;
using Bmp.Domain.Common;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Bmp.Web.Pages.Suppliers;

public sealed class IndexModel(
    IPermissionService permissions,
    IHandler<ListSuppliersQuery, Result<IReadOnlyList<SupplierView>>> list,
    IHandler<CreateSupplierCommand, Result<Guid>> create,
    IHandler<SetSupplierStatusCommand, Result> setStatus) : PageModel
{
    public IReadOnlyList<SupplierView> Suppliers { get; private set; } = [];

    public bool CanManage { get; private set; }

    public string? Search { get; private set; }

    public string? Message { get; private set; }

    public bool Failed { get; private set; }

    public List<string> Details { get; } = [];

    public Task OnGetAsync(string? search) => LoadAsync(search);

    public async Task<IActionResult> OnPostCreateAsync(
        string? code, string? name, string? nameAr, string? taxNumber, string? phone, string? email, string? city, int? paymentTermDays, string? bankDetails)
    {
        var party = new PartyInput(code ?? string.Empty, name ?? string.Empty, nameAr, taxNumber, phone, email, null, city, null, paymentTermDays);
        return await Done(await create.HandleAsync(new CreateSupplierCommand(party, bankDetails), HttpContext.RequestAborted), "Supplier created.");
    }

    public async Task<IActionResult> OnPostStatusAsync(Guid id, bool active) =>
        await Done(await setStatus.HandleAsync(new SetSupplierStatusCommand(id, active), HttpContext.RequestAborted), "Supplier updated.");

    private async Task<IActionResult> Done(Result result, string success)
    {
        Failed = result.IsFailure;
        Message = result.IsFailure ? result.Error.Message : success;
        if (result.IsFailure)
        {
            Details.AddRange(result.Error.Details?.SelectMany(d => d.Value) ?? []);
        }

        await LoadAsync(null);
        return Page();
    }

    private async Task LoadAsync(string? search)
    {
        Search = search;
        CanManage = (await permissions.GetAccessAsync(HttpContext.RequestAborted))?.Has(Permissions.Suppliers.Manage) == true;
        var suppliers = await list.HandleAsync(new ListSuppliersQuery(search), HttpContext.RequestAborted);
        Suppliers = suppliers.IsSuccess ? suppliers.Value : [];
    }
}
