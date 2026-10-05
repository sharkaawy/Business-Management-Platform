using Bmp.Application.Abstractions;
using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Authorization;
using Bmp.Domain.Common;
using Bmp.Domain.Platform;
using Microsoft.EntityFrameworkCore;

namespace Bmp.Application.Activities;

public sealed record ApproveActivityCommand(Guid ActivityId) : ICommand<Result>;

public sealed record RejectActivityCommand(Guid ActivityId, string? Reason) : ICommand<Result>;

public sealed record SuspendActivityCommand(Guid ActivityId, string? Reason) : ICommand<Result>;

public sealed record ReactivateActivityCommand(Guid ActivityId) : ICommand<Result>;

public sealed record CancelActivityCommand(Guid ActivityId, string? Reason) : ICommand<Result>;

/// <summary>
/// Platform Admin transitions of an Activity (ACT-3, ACT-5, ACT-7, ACT-8). They run without a tenant (AR-23): the
/// target is named explicitly, and <c>platform.Activity</c> is not a tenant table. Each writes an audit entry with
/// the reason (AUD, Rules §13.1).
/// </summary>
internal static class ActivityTransition
{
    public static async Task<Result> ApplyAsync(
        IAppDbContext db,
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

[PlatformAdminOnly]
public sealed class ApproveActivityHandler(IAppDbContext db, IAuditWriter audit, ICurrentUser user, IClock clock)
{
    public Task<Result> HandleAsync(ApproveActivityCommand command, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        return ActivityTransition.ApplyAsync(
            db, audit, command.ActivityId, "Activity.Approved", null,
            a => a.Approve(user.UserId, clock.UtcNow.UtcDateTime), cancellationToken);
    }
}

[PlatformAdminOnly]
public sealed class RejectActivityHandler(IAppDbContext db, IAuditWriter audit)
{
    public Task<Result> HandleAsync(RejectActivityCommand command, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        return ActivityTransition.ApplyAsync(
            db, audit, command.ActivityId, "Activity.Rejected", command.Reason, a => a.Reject(command.Reason), cancellationToken);
    }
}

[PlatformAdminOnly]
public sealed class SuspendActivityHandler(IAppDbContext db, IAuditWriter audit)
{
    public Task<Result> HandleAsync(SuspendActivityCommand command, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        return ActivityTransition.ApplyAsync(
            db, audit, command.ActivityId, "Activity.Suspended", command.Reason, a => a.Suspend(command.Reason), cancellationToken);
    }
}

[PlatformAdminOnly]
public sealed class ReactivateActivityHandler(IAppDbContext db, IAuditWriter audit)
{
    public Task<Result> HandleAsync(ReactivateActivityCommand command, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        return ActivityTransition.ApplyAsync(
            db, audit, command.ActivityId, "Activity.Reactivated", null, a => a.Reactivate(), cancellationToken);
    }
}

[PlatformAdminOnly]
public sealed class CancelActivityHandler(IAppDbContext db, IAuditWriter audit, IClock clock)
{
    public Task<Result> HandleAsync(CancelActivityCommand command, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        return ActivityTransition.ApplyAsync(
            db, audit, command.ActivityId, "Activity.Cancelled", command.Reason,
            a => a.Cancel(command.Reason, clock.UtcNow.UtcDateTime), cancellationToken);
    }
}
