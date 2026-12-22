using Bmp.Application.Abstractions;
using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Hr;
using Bmp.Domain.Common;
using Microsoft.AspNetCore.Mvc;

namespace Bmp.Web.Pages.Hr.My;

public sealed class PayslipModel(
    IPermissionService permissions,
    IHandler<GetMyPayslipQuery, Result<PayslipView>> get) : BmpPageModel(permissions)
{
    public PayslipView? Slip { get; private set; }

    public async Task<IActionResult> OnGetAsync(Guid runId)
    {
        await LoadAccessAsync();
        var slip = await get.HandleAsync(new GetMyPayslipQuery(runId), Ct);
        Slip = slip.IsSuccess ? slip.Value : null;
        return Slip is null ? NotFound() : Page();
    }
}
