using Bmp.Domain.Common;

namespace Bmp.Domain.Platform;

public enum SubscriptionStatus
{
    Trial,
    Active,
    GracePeriod,
    Expired,
    Cancelled,
}

/// <summary>
/// An Activity's plan over time (ERD §3.7). At most one subscription is current (SUB-1); the current one decides
/// the effective modules and limits (PLN-1, PLN-7). Transitions and the idempotent job arrive in Phase 2.4.
/// </summary>
public sealed class Subscription : TenantEntity, IHasRowVersion, IAudited
{
    private Subscription()
    {
    }

    public Guid PlanId { get; private set; }

    public SubscriptionStatus Status { get; private set; }

    public DateTime StartAtUtc { get; private set; }

    public DateTime EndAtUtc { get; private set; }

    public DateTime? GraceEndsAtUtc { get; private set; }

    public bool AutoRenew { get; private set; }

    /// <summary>SUB-7: a downgrade waits for the end of the cycle.</summary>
    public Guid? PendingPlanId { get; private set; }

    public DateTime? CancelledAtUtc { get; private set; }

    public DateTime? ExpiredAtUtc { get; private set; }

    public byte[] RowVersion { get; private set; } = [];

    /// <summary>Trial, Active and GracePeriod: the statuses that keep the plan's modules and limits in force (SUB-1).</summary>
    public bool IsCurrent => Status is SubscriptionStatus.Trial or SubscriptionStatus.Active or SubscriptionStatus.GracePeriod;

    /// <summary>SUB-2: starts as a Trial at approval, or Active when payment is confirmed.</summary>
    public static Subscription Start(Guid planId, bool isTrial, DateTime startAtUtc, DateTime endAtUtc, bool autoRenew)
    {
        if (planId == Guid.Empty)
        {
            throw new DomainException("A subscription needs a plan.");
        }

        if (endAtUtc <= startAtUtc)
        {
            throw new DomainException("A subscription must end after it starts.");
        }

        return new Subscription
        {
            PlanId = planId,
            Status = isTrial ? SubscriptionStatus.Trial : SubscriptionStatus.Active,
            StartAtUtc = startAtUtc,
            EndAtUtc = endAtUtc,
            AutoRenew = autoRenew && !isTrial,
        };
    }
}

/// <summary>PLN-7: a Platform Admin overrides one plan limit for one Activity. <c>Value</c> null or -1 means unlimited.</summary>
public sealed class ActivityLimitOverride : TenantEntity, IAudited
{
    private ActivityLimitOverride()
    {
        LimitKey = Reason = string.Empty;
    }

    public string LimitKey { get; private set; }

    public long? Value { get; private set; }

    public string Reason { get; private set; }

    public DateTime? ExpiresAtUtc { get; private set; }

    public bool IsUnlimited => Value is null or -1;

    public static ActivityLimitOverride Create(string limitKey, long? value, string reason, DateTime? expiresAtUtc)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(limitKey);
        if (string.IsNullOrWhiteSpace(reason))
        {
            throw new DomainException("A limit override needs a reason (PLN-3).");
        }

        if (value is < -1)
        {
            throw new DomainException("A limit is -1 (unlimited) or zero and above.");
        }

        return new ActivityLimitOverride { LimitKey = limitKey, Value = value, Reason = reason.Trim(), ExpiresAtUtc = expiresAtUtc };
    }

    public bool IsEffectiveAt(DateTime nowUtc) => ExpiresAtUtc is null || ExpiresAtUtc > nowUtc;
}
