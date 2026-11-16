using Bmp.Application.Abstractions;
using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Sales;
using Bmp.Domain.Common;
using Microsoft.AspNetCore.Mvc;

namespace Bmp.Web.Pages.Sales.CreditNotes;

public sealed class DetailsModel(
    IPermissionService permissions,
    IHandler<GetCreditNoteQuery, Result<CreditNoteView>> get) : BmpPageModel(permissions)
{
    public CreditNoteView? Note { get; private set; }

    [BindProperty(SupportsGet = true)]
    public Guid Id { get; set; }

    public async Task<IActionResult> OnGetAsync()
    {
        await LoadAccessAsync();
        var result = await get.HandleAsync(new GetCreditNoteQuery(Id), Ct);
        Note = result.IsSuccess ? result.Value : null;
        return Note is null ? NotFound() : Page();
    }
}
