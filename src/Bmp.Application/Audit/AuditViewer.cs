using Bmp.Application.Abstractions;
using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Authorization;
using Bmp.Application.Querying;
using Bmp.Domain.Audit;
using Bmp.Domain.Common;
using Microsoft.EntityFrameworkCore;

namespace Bmp.Application.Audit;

public sealed record SearchAuditQuery(
    string? Action = null,
    string? EntityType = null,
    Guid? UserId = null,
    DateTime? FromUtc = null,
    DateTime? ToUtc = null,
    int Page = 1,
    int PageSize = PageRequest.DefaultPageSize) : IQuery<Result<PagedResult<AuditEntryView>>>;

public sealed record AuditEntryView(
    long Id,
    DateTime OccurredAtUtc,
    string Actor,
    Guid? UserId,
    string? UserName,
    string Action,
    string? EntityType,
    string? EntityId,
    string? OldValues,
    string? NewValues,
    string? Reason,
    string? IpAddress);

/// <summary>The action names the log of this Activity contains, for the filter drop-down.</summary>
public sealed record ListAuditActionsQuery : IQuery<Result<IReadOnlyList<string>>>;

/// <summary>
/// AUD-3: viewing needs <c>Audit.View</c> and shows this Activity's entries only. <c>AuditLog</c> is not a tenant table,
/// so the Activity filter below is the isolation: it is applied here, once, and the tests pin it.
/// </summary>
[RequiresPermission(Permissions.Audit.View)]
[RequiresModule(ModuleCodes.Audit)]
public sealed class SearchAuditHandler(IAppDbContext db, ITenantContext tenant, IUserDirectory directory)
    : IHandler<SearchAuditQuery, Result<PagedResult<AuditEntryView>>>
{
    public async Task<Result<PagedResult<AuditEntryView>>> HandleAsync(SearchAuditQuery request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var activityId = tenant.ActivityId;
        var query = db.Set<AuditLog>().AsNoTracking().Where(a => a.ActivityId == activityId);
        if (!string.IsNullOrWhiteSpace(request.Action))
        {
            var action = request.Action.Trim();
            query = query.Where(a => a.Action == action);
        }

        if (!string.IsNullOrWhiteSpace(request.EntityType))
        {
            var entityType = request.EntityType.Trim();
            query = query.Where(a => a.EntityType == entityType);
        }

        if (request.UserId is { } userId)
        {
            query = query.Where(a => a.UserId == userId);
        }

        if (request.FromUtc is { } from)
        {
            query = query.Where(a => a.OccurredAtUtc >= from);
        }

        if (request.ToUtc is { } to)
        {
            query = query.Where(a => a.OccurredAtUtc < to);
        }

        var page = await query
            .OrderByDescending(a => a.OccurredAtUtc).ThenByDescending(a => a.Id)
            .ToPagedAsync(
                a => new
                {
                    a.Id, a.OccurredAtUtc, a.Actor, a.UserId, a.Action, a.EntityType, a.EntityId, a.OldValues, a.NewValues, a.Reason, a.IpAddress,
                },
                new PageRequest(request.Page, request.PageSize),
                cancellationToken);

        var names = await directory.GetAsync(page.Items.Where(a => a.UserId.HasValue).Select(a => a.UserId!.Value), cancellationToken);
        var items = page.Items.Select(a => new AuditEntryView(
            a.Id, a.OccurredAtUtc, a.Actor, a.UserId,
            a.UserId is { } id && names.TryGetValue(id, out var user) ? user.FullName : null,
            a.Action, a.EntityType, a.EntityId, a.OldValues, a.NewValues, a.Reason, a.IpAddress)).ToList();
        return new PagedResult<AuditEntryView>(items, page.Page, page.PageSize, page.TotalCount);
    }
}

[RequiresPermission(Permissions.Audit.View)]
[RequiresModule(ModuleCodes.Audit)]
public sealed class ListAuditActionsHandler(IAppDbContext db, ITenantContext tenant) : IHandler<ListAuditActionsQuery, Result<IReadOnlyList<string>>>
{
    public async Task<Result<IReadOnlyList<string>>> HandleAsync(ListAuditActionsQuery request, CancellationToken cancellationToken = default)
    {
        var activityId = tenant.ActivityId;
        var actions = await db.Set<AuditLog>().AsNoTracking()
            .Where(a => a.ActivityId == activityId)
            .Select(a => a.Action)
            .Distinct()
            .OrderBy(a => a)
            .ToListAsync(cancellationToken);
        return Result.Success<IReadOnlyList<string>>(actions);
    }
}
