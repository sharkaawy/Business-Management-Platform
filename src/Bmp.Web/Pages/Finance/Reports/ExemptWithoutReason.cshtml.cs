using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Reports;
using Bmp.Domain.Common;
using Microsoft.AspNetCore.Mvc;

namespace Bmp.Web.Pages.Finance.Reports;

/// <summary>CN-013: exempt lines issued before the exemption reason was required, for the accountant's review.</summary>
public sealed class ExemptWithoutReasonModel(
    Bmp.Application.Abstractions.IPermissionService permissions,
    IHandler<ExemptWithoutReasonQuery, Result<IReadOnlyList<ExemptWithoutReasonRow>>> report) : BmpPageModel(permissions)
{
    public IReadOnlyList<ExemptWithoutReasonRow> Rows { get; private set; } = [];

    [BindProperty(SupportsGet = true)]
    public DateOnly? From { get; set; }

    [BindProperty(SupportsGet = true)]
    public DateOnly? To { get; set; }

    public async Task OnGetAsync()
    {
        await LoadAccessAsync();
        var result = await report.HandleAsync(new ExemptWithoutReasonQuery(From, To), Ct);
        if (result.IsSuccess)
        {
            Rows = result.Value;
        }
        else
        {
            Show(result, string.Empty);
        }
    }
}
