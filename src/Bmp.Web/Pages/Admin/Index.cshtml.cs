using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Admin;
using Bmp.Application.Querying;
using Bmp.Domain.Common;
using Bmp.Domain.Platform;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Bmp.Web.Pages.Admin;

public sealed class IndexModel(IHandler<ListActivitiesQuery, Result<PagedResult<ActivitySummary>>> list) : PageModel
{
    public ActivityStatus? Status { get; private set; }

    public PagedResult<ActivitySummary>? Result { get; private set; }

    public string? Error { get; private set; }

    public async Task OnGetAsync(ActivityStatus? status, int page = 1)
    {
        Status = status;
        var result = await list.HandleAsync(new ListActivitiesQuery(status, page), HttpContext.RequestAborted);
        if (result.IsFailure)
        {
            Error = result.Error.Message;
            return;
        }

        Result = result.Value;
    }
}