using Bmp.Application.Abstractions;
using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Authorization;
using Bmp.Domain.Common;
using Bmp.Domain.Platform;
using Microsoft.EntityFrameworkCore;

namespace Bmp.Application.Activities;

public sealed record ApproveActivityCommand(Guid Id) : ICommand<Result>;

public sealed record RejectActivityCommand(Guid Id, string? Reason) : ICommand<Result>;

public sealed record SuspendActivityCommand(Guid Id, string? Reason) : ICommand<Result>;

public sealed record ReactivateActivityCommand(Guid Id) : ICommand<Result>;

public sealed record CancelActivityCommand(Guid Id, string? Reason) : ICommand<Result>;

/// <summary>
/// Platform Admin transitions of an Activity (ACT-3, ACT-5, ACT-7, ACT-8). They run without a tenant (AR-23): the
/// target is named explicitly, and <c>platform.Activity</c> is not a tenant table. Each writes an audit entry with
/// the reason (AUD, Rules §13.1).
/// </summary>
internal static class ActivityTransition
{
    public static async Task<Result> ApplyAsync(
        IAppDbContext db,
        ITenantContext tenant,
        ITenantScope scope,
        IAuditWriter audit,
        Guid activityId,
        string action,
        string? reason,
        Func<Activity, Result> transition,
        CancellationToken cancellationToken)
    {
        var activity = await db.Set<Activity>().SingleOrDefaultAsync(a => a.Id == activityId, cancellationToken);
        if (activity is null)
        {
            return Error.NotFound("ACT-3", "Errors.Activities.NotFound");
        }

        // The entry belongs to the Activity it concerns, so its owners can read it (AUD-3).
        using var _ = scope.BeginPlatform(activityId);
        var before = activity.Status;
        var result = transition(activity);
        if (result.IsFailure)
        {
            return result;
        }

        audit.Record(action, nameof(Activity), activityId.ToString(), new { Status = before }, new { activity.Status }, reason);
        await db.SaveChangesAsync(cancellationToken);
        return result;
    }
}

/// <summary>
/// ACT-3 and CN-002: approval activates the Activity and, in the same transaction, starts its one trial
/// subscription (SUB-3) and applies the trial plan's modules (PLN-2).
/// </summary>
[PlatformAdminOnly]
public sealed class ApproveActivityHandler(
    IAppDbContext db,
    ITenantScope scope,
    IAuditWriter audit,
    ICurrentUser user,
    IClock clock)
    : IHandler<ApproveActivityCommand, Result>
{
    public async Task<Result> HandleAsync(ApproveActivityCommand command, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        var activity = await db.Set<Activity>().SingleOrDefaultAsync(a => a.Id == command.Id, cancellationToken);
        if (activity is null)
        {
            return Error.NotFound("ACT-3", "Errors.Activities.NotFound");
        }

        var now = clock.UtcNow.UtcDateTime;
        var approved = activity.Approve(user.UserId, now);
        if (approved.IsFailure)
        {
            return approved;
        }

        var trialStarted = activity.StartTrial(now);
        if (trialStarted.IsFailure)
        {
            return trialStarted;
        }

        var plan = await db.Set<Plan>().FirstOrDefaultAsync(p => p.IsTrial && p.Status == CatalogStatus.Active, cancellationToken)
            ?? throw new InvalidOperationException("No active trial plan is configured.");

        using var _ = scope.BeginPlatform(activity.Id);
        db.Set<Subscription>().Add(Subscription.Start(plan.Id, isTrial: true, now, now.AddDays(plan.TrialDays!.Value), autoRenew: false));
        await Subscriptions.PlanModuleSync.ApplyAsync(db, plan.Id, cancellationToken);

        audit.Record("Activity.Approved", nameof(Activity), activity.Id.ToString(), new { Status = ActivityStatus.PendingApproval }, new { activity.Status });
        await db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}
[PlatformAdminOnly]
public sealed class RejectActivityHandler(IAppDbContext db, ITenantContext tenant, ITenantScope scope, IAuditWriter audit)
    : IHandler<RejectActivityCommand, Result>
{
    public Task<Result> HandleAsync(RejectActivityCommand command, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        return ActivityTransition.ApplyAsync(
            db, tenant, scope, audit, command.Id, "Activity.Rejected", command.Reason, a => a.Reject(command.Reason), cancellationToken);
    }
}

[PlatformAdminOnly]
public sealed class SuspendActivityHandler(IAppDbContext db, ITenantContext tenant, ITenantScope scope, IAuditWriter audit)
    : IHandler<SuspendActivityCommand, Result>
{
    public Task<Result> HandleAsync(SuspendActivityCommand command, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        return ActivityTransition.ApplyAsync(
            db, tenant, scope, audit, command.Id, "Activity.Suspended", command.Reason, a => a.Suspend(command.Reason), cancellationToken);
    }
}

[PlatformAdminOnly]
public sealed class ReactivateActivityHandler(IAppDbContext db, ITenantContext tenant, ITenantScope scope, IAuditWriter audit)
    : IHandler<ReactivateActivityCommand, Result>
{
    public Task<Result> HandleAsync(ReactivateActivityCommand command, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        return ActivityTransition.ApplyAsync(
            db, tenant, scope, audit, command.Id, "Activity.Reactivated", null, a => a.Reactivate(), cancellationToken);
    }
}

[PlatformAdminOnly]
public sealed class CancelActivityHandler(IAppDbContext db, ITenantContext tenant, ITenantScope scope, IAuditWriter audit, IClock clock)
    : IHandler<CancelActivityCommand, Result>
{
    public Task<Result> HandleAsync(CancelActivityCommand command, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        return ActivityTransition.ApplyAsync(
            db, tenant, scope, audit, command.Id, "Activity.Cancelled", command.Reason,
            a => a.Cancel(command.Reason, clock.UtcNow.UtcDateTime), cancellationToken);
    }
}
