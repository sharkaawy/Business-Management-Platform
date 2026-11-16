using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Audit;
using Bmp.Application.Querying;
using Bmp.Domain.Common;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Bmp.Web.Pages.Audit;

public sealed class IndexModel(
    IHandler<SearchAuditQuery, Result<PagedResult<AuditEntryView>>> search,
    IHandler<ListAuditActionsQuery, Result<IReadOnlyList<string>>> listActions) : PageModel
{
    public PagedResult<AuditEntryView>? Result { get; private set; }

    public IReadOnlyList<string> Actions { get; private set; } = [];

    public string? Action { get; private set; }

    public DateOnly? From { get; private set; }

    public DateOnly? To { get; private set; }

    public string? Error { get; private set; }

    public async Task OnGetAsync(string? action, DateOnly? from, DateOnly? to, int page = 1)
    {
        Action = action;
        From = from;
        To = to;

        var actions = await listActions.HandleAsync(new ListAuditActionsQuery(), HttpContext.RequestAborted);
        Actions = actions.IsSuccess ? actions.Value : [];

        var query = new SearchAuditQuery(
            action,
            FromUtc: from?.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc),
            ToUtc: to?.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc),
            Page: page);
        var result = await search.HandleAsync(query, HttpContext.RequestAborted);
        if (result.IsFailure)
        {
            Error = result.Error.Message;
            return;
        }

        Result = result.Value;
    }
}