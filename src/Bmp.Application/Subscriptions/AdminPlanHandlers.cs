using Bmp.Application.Abstractions;
using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Authorization;
using Bmp.Domain.Common;
using Bmp.Domain.Platform;
using Microsoft.EntityFrameworkCore;

namespace Bmp.Application.Subscriptions;

/// <summary>SUB-10: the Platform Admin grants extra days. A reason is required and audited.</summary>
public sealed record ExtendSubscriptionCommand(Guid Id, int Days, string? Reason) : ICommand<Result>;

/// <summary>PLN-7: override one plan limit for one Activity. <c>Value</c> null or -1 means unlimited.</summary>
public sealed record SetLimitOverrideCommand(Guid Id, string LimitKey, long? Value, string? Reason, DateTime? ExpiresAtUtc) : ICommand<Result>;

public sealed record RemoveLimitOverrideCommand(Guid Id, string LimitKey) : ICommand<Result>;

[PlatformAdminOnly]
public sealed class ExtendSubscriptionHandler(IAppDbContext db, ITenantContext tenant, ITenantScope scope, IAuditWriter audit)
    : IHandler<ExtendSubscriptionCommand, Result>
{
    public async Task<Result> HandleAsync(ExtendSubscriptionCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (string.IsNullOrWhiteSpace(request.Reason))
        {
            return Error.Validation("SUB-10", "Errors.Subscriptions.ReasonRequired");
        }

        var (activity, error) = await SubscriptionTarget.OpenAsync(db, tenant, scope, request.Id, cancellationToken);
        if (error is not null)
        {
            return error;
        }

        using var _ = scope.BeginPlatform(activity!.Id);

        var subscription = await db.Set<Subscription>()
            .Where(s => s.Status == SubscriptionStatus.Trial || s.Status == SubscriptionStatus.Active)
            .SingleOrDefaultAsync(cancellationToken);
        if (subscription is null)
        {
            return Error.BusinessRule("SUB-10", "Errors.Subscriptions.CannotExtend");
        }

        var before = subscription.EndAtUtc;
        var result = subscription.Extend(request.Days);
        if (result.IsFailure)
        {
            return result;
        }

        audit.Record(
            "Subscription.Extended", nameof(Subscription), subscription.Id.ToString(),
            new { EndAtUtc = before }, new { subscription.EndAtUtc }, request.Reason);
        await db.SaveChangesAsync(cancellationToken);
        return result;
    }
}

[PlatformAdminOnly]
public sealed class SetLimitOverrideHandler(IAppDbContext db, ITenantContext tenant, ITenantScope scope, IAuditWriter audit, IClock clock)
    : IHandler<SetLimitOverrideCommand, Result>
{
    public async Task<Result> HandleAsync(SetLimitOverrideCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!LimitKeys.All.Any(l => l.Key == request.LimitKey))
        {
            return Error.Validation("PLN-7", "Errors.Limits.Unknown");
        }

        if (string.IsNullOrWhiteSpace(request.Reason))
        {
            return Error.Validation("PLN-3", "Errors.Limits.ReasonRequired");
        }

        if (request.Value is < -1 || request.ExpiresAtUtc <= clock.UtcNow.UtcDateTime)
        {
            return Error.Validation("PLN-7", "Errors.Limits.InvalidOverride");
        }

        var (activity, error) = await SubscriptionTarget.OpenAsync(db, tenant, scope, request.Id, cancellationToken);
        if (error is not null)
        {
            return error;
        }

        using var _ = scope.BeginPlatform(activity!.Id);

        var existing = await db.Set<ActivityLimitOverride>().SingleOrDefaultAsync(o => o.LimitKey == request.LimitKey, cancellationToken);
        var before = existing is null ? null : new { existing.Value, existing.ExpiresAtUtc };
        if (existing is null)
        {
            db.Set<ActivityLimitOverride>().Add(ActivityLimitOverride.Create(request.LimitKey, request.Value, request.Reason, request.ExpiresAtUtc));
        }
        else
        {
            existing.Update(request.Value, request.Reason, request.ExpiresAtUtc);
        }

        audit.Record(
            "Activity.LimitOverrideSet", nameof(ActivityLimitOverride), request.LimitKey,
            before, new { request.Value, request.ExpiresAtUtc }, request.Reason);
        await db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}

[PlatformAdminOnly]
public sealed class RemoveLimitOverrideHandler(IAppDbContext db, ITenantContext tenant, ITenantScope scope, IAuditWriter audit)
    : IHandler<RemoveLimitOverrideCommand, Result>
{
    public async Task<Result> HandleAsync(RemoveLimitOverrideCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var (activity, error) = await SubscriptionTarget.OpenAsync(db, tenant, scope, request.Id, cancellationToken);
        if (error is not null)
        {
            return error;
        }

        using var _ = scope.BeginPlatform(activity!.Id);

        var existing = await db.Set<ActivityLimitOverride>().SingleOrDefaultAsync(o => o.LimitKey == request.LimitKey, cancellationToken);
        if (existing is null)
        {
            return Error.NotFound("PLN-7", "Errors.Limits.NoOverride");
        }

        db.Set<ActivityLimitOverride>().Remove(existing);
        audit.Record("Activity.LimitOverrideRemoved", nameof(ActivityLimitOverride), request.LimitKey, new { existing.Value, existing.ExpiresAtUtc });
        await db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}
