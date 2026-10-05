using Bmp.Application.Abstractions;
using Bmp.Application.Authorization;
using Bmp.Domain.Common;
using Bmp.Domain.Platform;
using Microsoft.EntityFrameworkCore;

namespace Bmp.Application.Limits;

/// <summary>The effective limit of one kind and how much of it the Activity uses. <c>Limit</c> null means unlimited.</summary>
public sealed record LimitStatus(string Key, long? Limit, long Used)
{
    public bool IsUnlimited => Limit is null;

    /// <summary>Zero when the Activity is at or above its limit (PLN-10 after a downgrade).</summary>
    public long? Remaining => Limit is null ? null : Math.Max(0, Limit.Value - Used);

    public bool Allows(int adding) => Limit is null || Used + adding <= Limit.Value;
}

/// <summary>
/// Plan limits for the current Activity (PLN-7..10). Call <see cref="EnsureCanAddAsync"/> in the command's own
/// transaction, immediately before the insert, so the count and the record belong together (PLN-8).
/// </summary>
public interface ILimitGuard
{
    Task<Result<LimitStatus>> GetAsync(string limitKey, CancellationToken cancellationToken = default);

    Task<Result> EnsureCanAddAsync(string limitKey, int adding = 1, CancellationToken cancellationToken = default);
}

/// <summary>
/// Counts what a limit measures (PLN-8: active, non-deleted records). Each module registers the counter for the
/// limit it owns, so the guard never learns about other modules' tables.
/// </summary>
public interface ILimitCounter
{
    string LimitKey { get; }

    Task<long> CountAsync(CancellationToken cancellationToken);
}

/// <summary>MAX_USERS counts memberships with <c>Status = Active</c>; pending invitations do not count (PLN-8).</summary>
internal sealed class MemberLimitCounter(IAppDbContext db) : ILimitCounter
{
    public string LimitKey => LimitKeys.MaxUsers;

    public Task<long> CountAsync(CancellationToken cancellationToken) =>
        db.Set<ActivityMembership>().LongCountAsync(m => m.Status == MembershipStatus.Active, cancellationToken);
}

internal sealed class LimitGuard(IAppDbContext db, IClock clock, IEnumerable<ILimitCounter> counters) : ILimitGuard
{
    public async Task<Result<LimitStatus>> GetAsync(string limitKey, CancellationToken cancellationToken = default)
    {
        var counter = counters.SingleOrDefault(c => c.LimitKey == limitKey)
            ?? throw new InvalidOperationException($"No counter is registered for limit '{limitKey}'.");

        var limit = await EffectiveLimitAsync(limitKey, cancellationToken);
        if (limit.IsFailure)
        {
            return limit.Error;
        }

        return new LimitStatus(limitKey, limit.Value, await counter.CountAsync(cancellationToken));
    }

    public async Task<Result> EnsureCanAddAsync(string limitKey, int adding = 1, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(adding, 1);

        var status = await GetAsync(limitKey, cancellationToken);
        if (status.IsFailure)
        {
            return status.Error;
        }

        if (status.Value.Allows(adding))
        {
            return Result.Success();
        }

        return new Error(
            "PLN-8",
            "Errors.Limits.Reached",
            ErrorType.BusinessRule,
            new Dictionary<string, string[]>
            {
                ["Limit"] = [limitKey],
                ["Max"] = [status.Value.Limit!.Value.ToString(System.Globalization.CultureInfo.InvariantCulture)],
                ["Used"] = [status.Value.Used.ToString(System.Globalization.CultureInfo.InvariantCulture)],
            });
    }

    /// <summary>PLN-7: an effective override wins; otherwise the current plan's limit. Null in the result = unlimited.</summary>
    private async Task<Result<long?>> EffectiveLimitAsync(string limitKey, CancellationToken cancellationToken)
    {
        var now = clock.UtcNow.UtcDateTime;
        var overrides = await db.Set<ActivityLimitOverride>().Where(o => o.LimitKey == limitKey).ToListAsync(cancellationToken);
        var active = overrides.FirstOrDefault(o => o.IsEffectiveAt(now));
        if (active is not null)
        {
            return Normalize(active.Value);
        }

        var planId = await db.Set<Subscription>()
            .Where(s => s.Status == SubscriptionStatus.Trial || s.Status == SubscriptionStatus.Active || s.Status == SubscriptionStatus.GracePeriod)
            .Select(s => (Guid?)s.PlanId)
            .SingleOrDefaultAsync(cancellationToken);
        if (planId is null)
        {
            return Error.BusinessRule("PLN-7", "Errors.Limits.NoSubscription");
        }

        var row = await db.Set<PlanLimit>()
            .Where(l => l.PlanId == planId && l.LimitKey == limitKey)
            .SingleOrDefaultAsync(cancellationToken)
            ?? throw new InvalidOperationException($"Plan {planId} defines no limit '{limitKey}'.");
        return Normalize(row.Value);
    }

    private static long? Normalize(long? value) => value is null or -1 ? null : value;
}
