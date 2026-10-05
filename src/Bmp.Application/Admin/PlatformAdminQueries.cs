using Bmp.Application.Abstractions;
using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Authorization;
using Bmp.Application.Querying;
using Bmp.Domain.Common;
using Bmp.Domain.Platform;
using Microsoft.EntityFrameworkCore;

namespace Bmp.Application.Admin;

public sealed record ListActivitiesQuery(ActivityStatus? Status, int Page = 1, int PageSize = PageRequest.DefaultPageSize)
    : IQuery<Result<PagedResult<ActivitySummary>>>;

public sealed record ActivitySummary(Guid Id, string Name, string RegistrationNumber, string CountryCode, ActivityStatus Status, DateTime CreatedAtUtc);

public sealed record GetActivityAdminQuery(Guid Id) : IQuery<Result<ActivityAdminView>>;

public sealed record SubscriptionView(
    string PlanCode, SubscriptionStatus Status, DateTime StartAtUtc, DateTime EndAtUtc, DateTime? GraceEndsAtUtc, bool AutoRenew, string? PendingPlanCode);

public sealed record ModuleView(string Code, bool IsEnabled, ModuleSource Source, string? Reason);

public sealed record ActivityAdminView(
    ActivitySummary Summary,
    string? TaxNumber,
    string? StatusReason,
    DateTime? ApprovedAtUtc,
    DateTime? ExportWindowEndsAtUtc,
    int ActiveMembers,
    SubscriptionView? Subscription,
    IReadOnlyList<ModuleView> Modules);

public sealed record ListPlansQuery : IQuery<Result<IReadOnlyList<PlanSummary>>>;

public sealed record PlanSummary(string Code, string Name, BillingCycle? BillingCycle);

/// <summary>P-3: the Platform Admin's view of every Activity. Runs without a tenant; Activity is not a tenant table.</summary>
[PlatformAdminOnly]
public sealed class ListActivitiesHandler(IAppDbContext db)
    : IHandler<ListActivitiesQuery, Result<PagedResult<ActivitySummary>>>
{
    public async Task<Result<PagedResult<ActivitySummary>>> HandleAsync(ListActivitiesQuery request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var query = db.Set<Activity>().AsNoTracking();
        if (request.Status is { } status)
        {
            query = query.Where(a => a.Status == status);
        }

        return await query
            .OrderByDescending(a => a.CreatedAtUtc)
            .ThenBy(a => a.Name)
            .ToPagedAsync(
                a => new ActivitySummary(a.Id, a.Name, a.RegistrationNumber, a.CountryCode, a.Status, a.CreatedAtUtc),
                new PageRequest(request.Page, request.PageSize),
                cancellationToken);
    }
}

[PlatformAdminOnly]
public sealed class GetActivityAdminHandler(IAppDbContext db, ITenantContext tenant, ITenantScope scope)
    : IHandler<GetActivityAdminQuery, Result<ActivityAdminView>>
{
    public async Task<Result<ActivityAdminView>> HandleAsync(GetActivityAdminQuery request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (tenant.HasTenant)
        {
            return Error.BusinessRule("ACT-3", "Errors.Activities.PlatformAdminOutsideActivity");
        }

        var activity = await db.Set<Activity>().AsNoTracking().SingleOrDefaultAsync(a => a.Id == request.Id, cancellationToken);
        if (activity is null)
        {
            return Error.NotFound("ACT-3", "Errors.Activities.NotFound");
        }

        using var _ = scope.BeginPlatform(activity.Id);

        var members = await db.Set<ActivityMembership>().CountAsync(m => m.Status == MembershipStatus.Active, cancellationToken);
        var plans = await db.Set<Plan>().AsNoTracking().ToDictionaryAsync(p => p.Id, p => p.Code, cancellationToken);
        var subscription = await db.Set<Subscription>().AsNoTracking().OrderByDescending(s => s.EndAtUtc).FirstOrDefaultAsync(cancellationToken);
        var modules = await db.Set<ActivityModule>().AsNoTracking().OrderBy(m => m.ModuleCode)
            .Select(m => new ModuleView(m.ModuleCode, m.IsEnabled, m.Source, m.Reason))
            .ToListAsync(cancellationToken);

        return new ActivityAdminView(
            new ActivitySummary(activity.Id, activity.Name, activity.RegistrationNumber, activity.CountryCode, activity.Status, activity.CreatedAtUtc),
            activity.TaxNumber,
            activity.StatusReason,
            activity.ApprovedAtUtc,
            activity.ExportWindowEndsAtUtc,
            members,
            subscription is null
                ? null
                : new SubscriptionView(
                    plans[subscription.PlanId], subscription.Status, subscription.StartAtUtc, subscription.EndAtUtc,
                    subscription.GraceEndsAtUtc, subscription.AutoRenew,
                    subscription.PendingPlanId is { } pending ? plans[pending] : null),
            modules);
    }
}

[PlatformAdminOnly]
public sealed class ListPlansHandler(IAppDbContext db) : IHandler<ListPlansQuery, Result<IReadOnlyList<PlanSummary>>>
{
    public async Task<Result<IReadOnlyList<PlanSummary>>> HandleAsync(ListPlansQuery request, CancellationToken cancellationToken = default)
    {
        var plans = await db.Set<Plan>().AsNoTracking()
            .Where(p => p.Status == CatalogStatus.Active && !p.IsTrial)
            .OrderBy(p => p.Code)
            .Select(p => new PlanSummary(p.Code, p.Name, p.BillingCycle))
            .ToListAsync(cancellationToken);
        return Result.Success<IReadOnlyList<PlanSummary>>(plans);
    }
}
