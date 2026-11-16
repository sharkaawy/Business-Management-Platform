using Bmp.Application.Abstractions;
using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Inventory;
using Bmp.Domain.Common;
using Microsoft.AspNetCore.Mvc;

namespace Bmp.Web.Pages.Inventory;

public sealed class LedgerModel(
    IPermissionService permissions,
    IHandler<StockLedgerQuery, Result<StockLedgerPage>> query) : BmpPageModel(permissions)
{
    public const int PageSize = 50;

    public StockLedgerPage? Entries { get; private set; }

    [BindProperty(SupportsGet = true)]
    public Guid WarehouseId { get; set; }

    [BindProperty(SupportsGet = true)]
    public Guid ProductId { get; set; }

    [BindProperty(SupportsGet = true)]
    public DateOnly? From { get; set; }

    [BindProperty(SupportsGet = true)]
    public DateOnly? To { get; set; }

    [BindProperty(SupportsGet = true)]
    public int Skip { get; set; }

    public bool ShowsCost => Entries?.Rows.Any(r => r.UnitCost is not null) == true;

    public async Task OnGetAsync()
    {
        await LoadAccessAsync();
        var result = await query.HandleAsync(new StockLedgerQuery(WarehouseId, ProductId, From, To, Math.Max(0, Skip), PageSize), Ct);
        if (result.IsSuccess)
        {
            Entries = result.Value;
        }
        else
        {
            Show(result, string.Empty);
        }
    }
}
