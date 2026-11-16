using Bmp.Application.Abstractions;
using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Catalog;
using Bmp.Domain.Common;
using Microsoft.AspNetCore.Mvc;

namespace Bmp.Web.Pages.Suppliers;

public sealed class EditModel(
    IPermissionService permissions,
    IHandler<GetSupplierQuery, Result<SupplierView>> get,
    IHandler<UpdateSupplierCommand, Result> update) : BmpPageModel(permissions)
{
    public SupplierView? Supplier { get; private set; }

    [BindProperty(SupportsGet = true)]
    public Guid Id { get; set; }

    [BindProperty]
    public string? Name { get; set; }

    [BindProperty]
    public string? NameAr { get; set; }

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
    public int? PaymentTermDays { get; set; }

    [BindProperty]
    public string? BankDetails { get; set; }

    [BindProperty]
    public string? Notes { get; set; }

    public async Task<IActionResult> OnGetAsync()
    {
        await LoadAsync(prefill: true);
        return Supplier is null ? NotFound() : Page();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        await LoadAccessAsync();
        var current = await get.HandleAsync(new GetSupplierQuery(Id), Ct);
        if (current.IsFailure)
        {
            return NotFound();
        }

        var party = new PartyInput(current.Value.Code, Name ?? string.Empty, NameAr, TaxNumber, Phone, Email, AddressLine, City, Notes, PaymentTermDays);
        var ok = Show(await update.HandleAsync(new UpdateSupplierCommand(Id, party, BankDetails), Ct), "Supplier saved.");
        await LoadAsync(prefill: ok);
        return Page();
    }

    private async Task LoadAsync(bool prefill)
    {
        await LoadAccessAsync();
        var result = await get.HandleAsync(new GetSupplierQuery(Id), Ct);
        Supplier = result.IsSuccess ? result.Value : null;
        if (prefill && Supplier is { } s)
        {
            (Name, NameAr, TaxNumber, Phone, Email, AddressLine, City, PaymentTermDays, BankDetails, Notes) =
                (s.Name, s.NameAr, s.TaxNumber, s.Phone, s.Email, s.AddressLine, s.City, s.PaymentTermDays, s.BankDetails, s.Notes);
        }
    }
}
