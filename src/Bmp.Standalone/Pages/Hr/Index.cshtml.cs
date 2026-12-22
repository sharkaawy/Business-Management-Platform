using Bmp.Application.Abstractions;
using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Hr;
using Bmp.Domain.Common;

namespace Bmp.Web.Pages.Hr;

public sealed class IndexModel(
    IPermissionService permissions,
    IHandler<GetHrDashboardQuery, Result<HrDashboardView>> dashboard) : BmpPageModel(permissions)
{
    public HrDashboardView? Data { get; private set; }

    public async Task OnGetAsync()
    {
        await LoadAccessAsync();
        var result = await dashboard.HandleAsync(new GetHrDashboardQuery(), Ct);
        Data = result.IsSuccess ? result.Value : null;
        if (result.IsFailure)
        {
            Show(result, string.Empty);
        }
    }
}
