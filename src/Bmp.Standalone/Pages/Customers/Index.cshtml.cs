using Bmp.Application.Abstractions;
using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Authorization;
using Bmp.Application.Catalog;
using Bmp.Domain.Common;
using Bmp.Domain.Core;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Bmp.Web.Pages.Customers;

public sealed class IndexModel(
    IPermissionService permissions,
    IHandler<ListCustomersQuery, Result<IReadOnlyList<CustomerView>>> list,
    IHandler<CreateCustomerCommand, Result<Guid>> create,
    IHandler<SetCustomerStatusCommand, Result> setStatus) : PageModel
{
    public IReadOnlyList<CustomerView> Customers { get; private set; } = [];

    public bool CanManage { get; private set; }

    public bool CanSetCreditLimit { get; private set; }

    public string? Search { get; private set; }

    public string? Message { get; private set; }

    public bool Failed { get; private set; }

    public List<string> Details { get; } = [];

    public Task OnGetAsync(string? search) => LoadAsync(search);

    public async Task<IActionResult> OnPostCreateAsync(
        string? code, string? name, string? nameAr, CustomerType customerType, string? taxNumber, string? phone, string? email,
        string? city, decimal? creditLimit, int? paymentTermDays)
    {
        var party = new PartyInput(code ?? string.Empty, name ?? string.Empty, nameAr, taxNumber, phone, email, null, city, null, paymentTermDays);
        return await Done(await create.HandleAsync(new CreateCustomerCommand(party, customerType, creditLimit), HttpContext.RequestAborted), "Customer created.");
    }

    public async Task<IActionResult> OnPostStatusAsync(Guid id, bool active) =>
        await Done(await setStatus.HandleAsync(new SetCustomerStatusCommand(id, active), HttpContext.RequestAborted), "Customer updated.");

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
        var access = await permissions.GetAccessAsync(HttpContext.RequestAborted);
        CanManage = access?.Has(Permissions.Customers.Manage) == true;
        CanSetCreditLimit = access?.Has(Permissions.Customers.ManageCreditLimit) == true;
        var customers = await list.HandleAsync(new ListCustomersQuery(search), HttpContext.RequestAborted);
        Customers = customers.IsSuccess ? customers.Value : [];
    }
}
