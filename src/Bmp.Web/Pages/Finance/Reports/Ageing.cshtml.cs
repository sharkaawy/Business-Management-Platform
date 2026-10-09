using Bmp.Application.Abstractions;
using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Finance;
using Bmp.Domain.Common;
using Microsoft.AspNetCore.Mvc;

namespace Bmp.Web.Pages.Finance.Reports;

public sealed class AgeingModel(IPermissionService permissions, IHandler<AgeingQuery, Result<AgeingReport>> ageing) : BmpPageModel(permissions)
{
    public AgeingReport? Report { get; private set; }

    /// <summary>"receivables" (what customers owe) or "payables" (what we owe suppliers).</summary>
    [BindProperty(SupportsGet = true)]
    public string Kind { get; set; } = "receivables";

    public bool IsPayables => string.Equals(Kind, "payables", StringComparison.OrdinalIgnoreCase);

    public async Task OnGetAsync()
    {
        await LoadAccessAsync();
        var result = await ageing.HandleAsync(new AgeingQuery(IsPayables ? AgeingKind.Payables : AgeingKind.Receivables), Ct);
        Show(result, string.Empty);
        if (result.IsSuccess)
        {
            Message = null;
            Report = result.Value;
        }
    }
}
