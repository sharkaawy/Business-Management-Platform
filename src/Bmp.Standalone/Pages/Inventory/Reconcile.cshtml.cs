using Bmp.Application.Abstractions;
using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Inventory;
using Bmp.Domain.Common;

namespace Bmp.Web.Pages.Inventory;

public sealed class ReconcileModel(
    IPermissionService permissions,
    IHandler<ReconcileStockQuery, Result<IReadOnlyList<StockDrift>>> query) : BmpPageModel(permissions)
{
    public IReadOnlyList<StockDrift> Drifts { get; private set; } = [];

    public async Task OnGetAsync()
    {
        await LoadAccessAsync();
        var result = await query.HandleAsync(new ReconcileStockQuery(), Ct);
        if (result.IsSuccess)
        {
            Drifts = result.Value;
        }
        else
        {
            Show(result, string.Empty);
        }
    }
}
