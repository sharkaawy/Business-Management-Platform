using Bmp.Application.Abstractions;
using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Hr;
using Bmp.Domain.Common;
using Microsoft.AspNetCore.Mvc;

namespace Bmp.Web.Pages.Hr.Payroll;

public sealed class PayslipModel(
    IPermissionService permissions,
    IHandler<GetPayslipQuery, Result<PayslipView>> get) : BmpPageModel(permissions)
{
    public PayslipView? Slip { get; private set; }

    public async Task<IActionResult> OnGetAsync(Guid runId, Guid employeeId)
    {
        await LoadAccessAsync();
        var slip = await get.HandleAsync(new GetPayslipQuery(runId, employeeId), Ct);
        Slip = slip.IsSuccess ? slip.Value : null;
        return Slip is null ? NotFound() : Page();
    }
}
