using Bmp.Domain.Common;

namespace Bmp.Domain.Platform;

/// <summary>Rules §1.1 and Rules §15.6.</summary>
public enum ActivityStatus
{
    Draft,
    PendingApproval,
    Active,
    Suspended,
    Cancelled,
    Archived,
    Rejected,
}

/// <summary>
/// The tenant root (ERD §3.3). Its <see cref="Entity.Id"/> is the <c>ActivityId</c> of every tenant row,
/// and every tenant table has an FK to it. The lifecycle transitions are added in Phase 2.1.
/// </summary>
public sealed class Activity : Entity, IHasRowVersion, IAudited
{
    private Activity()
    {
        Name = RegistrationNumber = CountryCode = CurrencyCode = TimeZone = DefaultCulture = string.Empty;
    }

    public string Name { get; private set; }

    public string? NameAr { get; private set; }

    /// <summary>Unique platform-wide (ACT-11).</summary>
    public string RegistrationNumber { get; private set; }

    public string? TaxNumber { get; private set; }

    public string CountryCode { get; private set; }

    /// <summary>Fixed in v1 (INV-12).</summary>
    public string CurrencyCode { get; private set; }

    /// <summary>IANA id used by <c>IActivityCalendar</c> (GEN-3).</summary>
    public string TimeZone { get; private set; }

    public string DefaultCulture { get; private set; }

    public ActivityStatus Status { get; private set; }

    public string? StatusReason { get; private set; }

    public DateTime? ApprovedAtUtc { get; private set; }

    public Guid? ApprovedBy { get; private set; }

    public DateTime? CancelledAtUtc { get; private set; }

    public DateTime? ExportWindowEndsAtUtc { get; private set; }

    public DateTime? ArchivedAtUtc { get; private set; }

    /// <summary>Trial once per Activity (SUB-3).</summary>
    public DateTime? TrialUsedAtUtc { get; private set; }

    public byte[] RowVersion { get; private set; } = [];

    /// <summary>ACT-1: a new Activity waits for Platform Admin approval.</summary>
    public static Activity Register(
        string name,
        string? nameAr,
        string registrationNumber,
        string? taxNumber,
        string countryCode,
        string currencyCode,
        string timeZone,
        string defaultCulture)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentException.ThrowIfNullOrWhiteSpace(registrationNumber);
        ArgumentException.ThrowIfNullOrWhiteSpace(countryCode);
        ArgumentException.ThrowIfNullOrWhiteSpace(currencyCode);
        ArgumentException.ThrowIfNullOrWhiteSpace(timeZone);
        ArgumentException.ThrowIfNullOrWhiteSpace(defaultCulture);

        return new Activity
        {
            Name = name.Trim(),
            NameAr = nameAr?.Trim(),
            RegistrationNumber = registrationNumber.Trim(),
            TaxNumber = taxNumber?.Trim(),
            CountryCode = countryCode,
            CurrencyCode = currencyCode,
            TimeZone = timeZone,
            DefaultCulture = defaultCulture,
            Status = ActivityStatus.PendingApproval,
        };
    }

    /// <summary>SUB-6: the reason stamped by the subscription job, so a valid renewal can lift exactly that suspension (ACT-7).</summary>
    public const string SubscriptionExpiredReason = "Subscription expired";

    /// <summary>ACT-9: how long a cancelled Activity can still export its data.</summary>
    public const int ExportWindowDays = 90;

    /// <summary>Statuses in which members may sign in to the Activity (ACT-4, ACT-6).</summary>
    public bool AllowsSignIn => Status is ActivityStatus.PendingApproval or ActivityStatus.Active or ActivityStatus.Suspended;

    /// <summary>ACT-4: a pending Activity may not run transactional modules; only an active one may.</summary>
    public bool AllowsTransactions => Status == ActivityStatus.Active;

    /// <summary>True when the job (not an admin) suspended this Activity because its subscription expired.</summary>
    public bool IsSuspendedForExpiry => Status == ActivityStatus.Suspended && StatusReason == SubscriptionExpiredReason;

    /// <summary>
    /// ACT-4, ACT-6, ACT-9: whether tenant data may be written. A pending Activity may (profile, settings, members);
    /// suspended, cancelled, archived and rejected ones may not.
    /// </summary>
    public static bool AllowsWrites(ActivityStatus status) => status is ActivityStatus.Draft or ActivityStatus.PendingApproval or ActivityStatus.Active;

    /// <summary>ACT-6: suspended means read and export only.</summary>
    public bool IsReadOnly => Status == ActivityStatus.Suspended;

    /// <summary>ACT-6, ACT-9: suspended Activities, and cancelled ones inside the export window, can export.</summary>
    public bool AllowsExport(DateTime nowUtc) =>
        Status is ActivityStatus.Active or ActivityStatus.Suspended
        || (Status == ActivityStatus.Cancelled && ExportWindowEndsAtUtc > nowUtc);

    /// <summary>ACT-3.</summary>
    public Result Approve(Guid by, DateTime nowUtc)
    {
        if (Status != ActivityStatus.PendingApproval)
        {
            return Illegal("ACT-3", "Approve");
        }

        Status = ActivityStatus.Active;
        StatusReason = null;
        ApprovedAtUtc = nowUtc;
        ApprovedBy = by;
        return Result.Success();
    }

    /// <summary>ACT-3: rejection needs a reason and is final for this registration.</summary>
    public Result Reject(string? reason)
    {
        if (Status != ActivityStatus.PendingApproval)
        {
            return Illegal("ACT-3", "Reject");
        }

        return NeedsReason("ACT-3", reason) ?? Move(ActivityStatus.Rejected, reason!);
    }

    /// <summary>ACT-5.</summary>
    public Result Suspend(string? reason)
    {
        if (Status != ActivityStatus.Active)
        {
            return Illegal("ACT-5", "Suspend");
        }

        return NeedsReason("ACT-5", reason) ?? Move(ActivityStatus.Suspended, reason!);
    }

    /// <summary>ACT-7.</summary>
    public Result Reactivate()
    {
        if (Status != ActivityStatus.Suspended)
        {
            return Illegal("ACT-7", "Reactivate");
        }

        Status = ActivityStatus.Active;
        StatusReason = null;
        return Result.Success();
    }

    /// <summary>ACT-8, ACT-9: access ends except the export window.</summary>
    public Result Cancel(string? reason, DateTime nowUtc)
    {
        if (Status is not (ActivityStatus.Active or ActivityStatus.Suspended))
        {
            return Illegal("ACT-8", "Cancel");
        }

        var missing = NeedsReason("ACT-8", reason);
        if (missing is not null)
        {
            return missing;
        }

        CancelledAtUtc = nowUtc;
        ExportWindowEndsAtUtc = nowUtc.AddDays(ExportWindowDays);
        return Move(ActivityStatus.Cancelled, reason!);
    }

    /// <summary>ACT-9: after the export window a cancelled Activity is archived. Called by a job; a no-op before the window ends.</summary>
    public Result Archive(DateTime nowUtc)
    {
        if (Status == ActivityStatus.Archived)
        {
            return Result.Success();
        }

        if (Status != ActivityStatus.Cancelled)
        {
            return Illegal("ACT-9", "Archive");
        }

        if (ExportWindowEndsAtUtc > nowUtc)
        {
            return Error.BusinessRule("ACT-9", "Errors.Activities.ExportWindowOpen");
        }

        Status = ActivityStatus.Archived;
        ArchivedAtUtc = nowUtc;
        return Result.Success();
    }

    /// <summary>SUB-3: the trial is granted once per Activity, and only to an active one.</summary>
    public Result StartTrial(DateTime nowUtc)
    {
        if (Status != ActivityStatus.Active)
        {
            return Illegal("SUB-3", "StartTrial");
        }

        if (TrialUsedAtUtc is not null)
        {
            return Error.Conflict("SUB-3", "Errors.Subscriptions.TrialAlreadyUsed");
        }

        TrialUsedAtUtc = nowUtc;
        return Result.Success();
    }

    private static Error? NeedsReason(string rule, string? reason) =>
        string.IsNullOrWhiteSpace(reason) ? Error.Validation(rule, "Errors.Activities.ReasonRequired") : null;

    private static Error Illegal(string rule, string action) =>
        Error.BusinessRule(rule, $"Errors.Activities.Cannot{action}");

    private Result Move(ActivityStatus status, string reason)
    {
        Status = status;
        StatusReason = reason.Trim();
        return Result.Success();
    }
}
