using Bmp.Application.Abstractions;
using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Sales;
using Bmp.Domain.Common;
using Microsoft.AspNetCore.Mvc;

namespace Bmp.Web.Pages.Sales.CreditNotes;

public sealed class IndexModel(
    IPermissionService permissions,
    IHandler<ListCreditNotesQuery, Result<IReadOnlyList<CreditNoteSummary>>> list) : BmpPageModel(permissions)
{
    public IReadOnlyList<CreditNoteSummary> Items { get; private set; } = [];

    [BindProperty(SupportsGet = true)]
    public Guid? CustomerId { get; set; }

    public async Task OnGetAsync()
    {
        await LoadAccessAsync();
        var items = await list.HandleAsync(new ListCreditNotesQuery(CustomerId), Ct);
        Items = items.IsSuccess ? items.Value : [];
    }
}
