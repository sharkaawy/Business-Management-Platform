using Bmp.Application.Abstractions;
using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Authorization;
using Bmp.Application.Catalog;
using Bmp.Domain.Common;
using Bmp.Domain.Core;
using Microsoft.AspNetCore.Mvc;

namespace Bmp.Web.Pages.Customers;

public sealed class EditModel(
    IPermissionService permissions,
    IHandler<GetCustomerQuery, Result<CustomerView>> get,
    IHandler<UpdateCustomerCommand, Result> update) : BmpPageModel(permissions)
{
    public CustomerView? Customer { get; private set; }

    [BindProperty(SupportsGet = true)]
    public Guid Id { get; set; }

    [BindProperty]
    public string? Name { get; set; }

    [BindProperty]
    public string? NameAr { get; set; }

    [BindProperty]
    public CustomerType CustomerType { get; set; }

    [BindProperty]
    public string? TaxNumber { get; set; }

    [BindProperty]
    public string? Phone { get; set; }

    [BindProperty]
    public string? Email { get; set; }

    [BindProperty]
    public string? AddressLine { get; set; }

    [BindProperty]
    public string? City { get; set; }

    [BindProperty]
    public decimal? CreditLimit { get; set; }

    [BindProperty]
    public int? PaymentTermDays { get; set; }

    [BindProperty]
    public string? Notes { get; set; }

    public bool CanSetCreditLimit => Can(Permissions.Customers.ManageCreditLimit);

    public async Task<IActionResult> OnGetAsync()
    {
        await LoadAsync(prefill: true);
        return Customer is null ? NotFound() : Page();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        await LoadAccessAsync();
        var current = await get.HandleAsync(new GetCustomerQuery(Id), Ct);
        if (current.IsFailure)
        {
            return NotFound();
        }

        // Without the credit-limit permission the form does not carry the limit, so the stored one is kept (MST-2).
        var limit = CanSetCreditLimit ? CreditLimit : current.Value.CreditLimit;
        var party = new PartyInput(current.Value.Code, Name ?? string.Empty, NameAr, TaxNumber, Phone, Email, AddressLine, City, Notes, PaymentTermDays);
        var ok = Show(await update.HandleAsync(new UpdateCustomerCommand(Id, party, CustomerType, limit), Ct), "Customer saved.");
        await LoadAsync(prefill: ok);
        return Page();
    }

    private async Task LoadAsync(bool prefill)
    {
        await LoadAccessAsync();
        var result = await get.HandleAsync(new GetCustomerQuery(Id), Ct);
        Customer = result.IsSuccess ? result.Value : null;
        if (prefill && Customer is { } c)
        {
            (Name, NameAr, CustomerType, TaxNumber, Phone, Email, AddressLine, City, CreditLimit, PaymentTermDays, Notes) =
                (c.Name, c.NameAr, c.CustomerType, c.TaxNumber, c.Phone, c.Email, c.AddressLine, c.City, c.CreditLimit, c.PaymentTermDays, c.Notes);
        }
    }
}
