using Bmp.Application.Abstractions;
using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Authorization;
using Bmp.Domain.Common;
using Bmp.Domain.Platform;
using Microsoft.EntityFrameworkCore;

namespace Bmp.Application.Subscriptions;

/// <summary>SUB-4, ACT-7: a confirmed payment renews the subscription and lifts an expiry suspension.</summary>
public sealed record RenewSubscriptionCommand(Guid Id) : ICommand<Result>;

/// <summary>SUB-7: <paramref name="Immediate"/> true for an upgrade, false for a downgrade that waits for the cycle end.</summary>
public sealed record ChangePlanCommand(Guid Id, string PlanCode, bool Immediate) : ICommand<Result>;

internal static class SubscriptionTarget
{
    public static async Task<(Activity? Activity, Error? Error)> OpenAsync(
        IAppDbContext db, ITenantContext tenant, ITenantScope scope, Guid id, CancellationToken cancellationToken)
    {
        if (tenant.HasTenant)
        {
            return (null, Error.BusinessRule("SUB-9", "Errors.Subscriptions.PlatformAdminOutsideActivity"));
        }

        var activity = await db.Set<Activity>().SingleOrDefaultAsync(a => a.Id == id, cancellationToken);
        return activity is null ? (null, Error.NotFound("SUB-9", "Errors.Activities.NotFound")) : (activity, null);
    }
}

[PlatformAdminOnly]
public sealed class RenewSubscriptionHandler(
    IAppDbContext db, ITenantContext tenant, ITenantScope scope, IAuditWriter audit, IClock clock)
    : IHandler<RenewSubscriptionCommand, Result>
{
    public async Task<Result> HandleAsync(RenewSubscriptionCommand command, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        var (activity, error) = await SubscriptionTarget.OpenAsync(db, tenant, scope, command.Id, cancellationToken);
        if (error is not null)
        {
            return error;
        }

        using var _ = scope.BeginPlatform(activity!.Id);

        var subscription = await db.Set<Subscription>()
            .Where(s => s.Status != SubscriptionStatus.Trial && s.Status != SubscriptionStatus.Cancelled)
            .OrderByDescending(s => s.EndAtUtc)
            .FirstOrDefaultAsync(cancellationToken);
        if (subscription is null)
        {
            return Error.NotFound("SUB-4", "Errors.Subscriptions.NothingToRenew");
        }

        var pendingBefore = subscription.PendingPlanId;
        var plan = await db.Set<Plan>().SingleAsync(p => p.Id == (pendingBefore ?? subscription.PlanId), cancellationToken);
        if (plan.BillingCycle is null)
        {
            return Error.BusinessRule("SUB-4", "Errors.Subscriptions.PlanHasNoBillingCycle");
        }

        var renewed = subscription.Renew(clock.UtcNow.UtcDateTime, plan.BillingCycle.Value);
        if (renewed.IsFailure)
        {
            return renewed.Error;
        }

        if (pendingBefore is not null)
        {
            await PlanModuleSync.ApplyAsync(db, renewed.Value, cancellationToken); // SUB-7: the downgrade lands now
        }

        audit.Record("Subscription.Renewed", nameof(Subscription), subscription.Id.ToString(), newValues: new { subscription.EndAtUtc, subscription.PlanId });

        if (activity.IsSuspendedForExpiry && activity.Reactivate().IsSuccess)
        {
            audit.Record("Activity.Reactivated", nameof(Activity), activity.Id.ToString(), reason: "Subscription renewed");
        }

        await db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}

[PlatformAdminOnly]
public sealed class ChangePlanHandler(
    IAppDbContext db, ITenantContext tenant, ITenantScope scope, IAuditWriter audit)
    : IHandler<ChangePlanCommand, Result>
{
    public async Task<Result> HandleAsync(ChangePlanCommand command, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        var (activity, error) = await SubscriptionTarget.OpenAsync(db, tenant, scope, command.Id, cancellationToken);
        if (error is not null)
        {
            return error;
        }

        var plan = await db.Set<Plan>().SingleOrDefaultAsync(p => p.Code == command.PlanCode && p.Status == CatalogStatus.Active && !p.IsTrial, cancellationToken);
        if (plan is null)
        {
            return Error.NotFound("SUB-7", "Errors.Subscriptions.UnknownPlan");
        }

        using var _ = scope.BeginPlatform(activity!.Id);

        var subscription = await db.Set<Subscription>()
            .SingleOrDefaultAsync(
                s => s.Status == SubscriptionStatus.Trial || s.Status == SubscriptionStatus.Active || s.Status == SubscriptionStatus.GracePeriod,
                cancellationToken);
        if (subscription is null)
        {
            return Error.BusinessRule("SUB-7", "Errors.Subscriptions.CannotChangePlan");
        }

        var changed = subscription.ChangePlan(plan.Id, command.Immediate);
        if (changed.IsFailure)
        {
            return changed;
        }

        if (command.Immediate)
        {
            await PlanModuleSync.ApplyAsync(db, plan.Id, cancellationToken);
        }

        audit.Record(
            command.Immediate ? "Subscription.PlanChanged" : "Subscription.DowngradeScheduled",
            nameof(Subscription), subscription.Id.ToString(), newValues: new { PlanCode = plan.Code });
        await db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}
