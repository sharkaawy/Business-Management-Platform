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

    /// <summary>SUB-5.</summary>
    public const int GraceDays = 7;

    /// <summary>SUB-5: after <c>EndAtUtc</c> the subscription is in grace for 7 days and everything keeps working.</summary>
    public Result EnterGrace(DateTime nowUtc)
    {
        if (Status is not (SubscriptionStatus.Trial or SubscriptionStatus.Active))
        {
            return Error.BusinessRule("SUB-5", "Errors.Subscriptions.CannotEnterGrace");
        }

        if (nowUtc < EndAtUtc)
        {
            return Error.BusinessRule("SUB-5", "Errors.Subscriptions.NotDue");
        }

        Status = SubscriptionStatus.GracePeriod;
        GraceEndsAtUtc = EndAtUtc.AddDays(GraceDays);
        return Result.Success();
    }

    /// <summary>SUB-6: the end of the grace period expires the subscription; the caller suspends the Activity.</summary>
    public Result Expire(DateTime nowUtc)
    {
        if (Status != SubscriptionStatus.GracePeriod)
        {
            return Error.BusinessRule("SUB-6", "Errors.Subscriptions.CannotExpire");
        }

        if (nowUtc < GraceEndsAtUtc)
        {
            return Error.BusinessRule("SUB-6", "Errors.Subscriptions.NotDue");
        }

        Status = SubscriptionStatus.Expired;
        ExpiredAtUtc = nowUtc;
        return Result.Success();
    }

    /// <summary>
    /// SUB-4: a renewal before expiry extends from the current end; one after expiry (grace or expired) starts from
    /// the payment date. A pending downgrade takes effect here (SUB-7). Returns the plan now in force.
    /// </summary>
    public Result<Guid> Renew(DateTime nowUtc, BillingCycle cycle)
    {
        if (Status is SubscriptionStatus.Trial or SubscriptionStatus.Cancelled)
        {
            return Error.BusinessRule("SUB-4", "Errors.Subscriptions.CannotRenew");
        }

        if (Status == SubscriptionStatus.Active && nowUtc < EndAtUtc)
        {
            EndAtUtc = AddCycle(EndAtUtc, cycle);
        }
        else
        {
            StartAtUtc = nowUtc;
            EndAtUtc = AddCycle(nowUtc, cycle);
        }

        Status = SubscriptionStatus.Active;
        GraceEndsAtUtc = null;
        ExpiredAtUtc = null;

        if (PendingPlanId is { } pending)
        {
            PlanId = pending;
            PendingPlanId = null;
        }

        return PlanId;
    }

    /// <summary>
    /// SUB-10: an admin grants extra days to a trial or active subscription (a reason is recorded by the caller). An
    /// ended subscription is renewed, not extended.
    /// </summary>
    public Result Extend(int days)
    {
        if (Status is not (SubscriptionStatus.Trial or SubscriptionStatus.Active))
        {
            return Error.BusinessRule("SUB-10", "Errors.Subscriptions.CannotExtend");
        }

        if (days is < 1 or > 365)
        {
            return Error.Validation("SUB-10", "Errors.Subscriptions.ExtensionRange");
        }

        EndAtUtc = EndAtUtc.AddDays(days);
        return Result.Success();
    }

    /// <summary>SUB-8: auto-renew stops; the subscription stays usable until its end.</summary>
    public Result Cancel(DateTime nowUtc)
    {
        if (!IsCurrent)
        {
            return Error.BusinessRule("SUB-8", "Errors.Subscriptions.CannotCancel");
        }

        AutoRenew = false;
        CancelledAtUtc ??= nowUtc;
        return Result.Success();
    }

    /// <summary>SUB-7: an upgrade applies at once, a downgrade waits for the end of the cycle (no proration).</summary>
    public Result ChangePlan(Guid newPlanId, bool immediate)
    {
        if (!IsCurrent)
        {
            return Error.BusinessRule("SUB-7", "Errors.Subscriptions.CannotChangePlan");
        }

        if (newPlanId == Guid.Empty || (newPlanId == PlanId && PendingPlanId is null))
        {
            return Error.Validation("SUB-7", "Errors.Subscriptions.SamePlan");
        }

        if (immediate)
        {
            PlanId = newPlanId;
            PendingPlanId = null;
        }
        else
        {
            PendingPlanId = newPlanId;
        }

        return Result.Success();
    }

    private static DateTime AddCycle(DateTime from, BillingCycle cycle) =>
        cycle == BillingCycle.Yearly ? from.AddYears(1) : from.AddMonths(1);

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

    /// <summary>Replaces the value, reason and expiry of an existing override (PLN-3).</summary>
    public void Update(long? value, string reason, DateTime? expiresAtUtc)
    {
        if (string.IsNullOrWhiteSpace(reason))
        {
            throw new DomainException("A limit override needs a reason (PLN-3).");
        }

        if (value is < -1)
        {
            throw new DomainException("A limit is -1 (unlimited) or zero and above.");
        }

        Value = value;
        Reason = reason.Trim();
        ExpiresAtUtc = expiresAtUtc;
    }

    public bool IsEffectiveAt(DateTime nowUtc) => ExpiresAtUtc is null || ExpiresAtUtc > nowUtc;
}
