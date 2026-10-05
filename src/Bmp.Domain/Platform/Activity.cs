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

    /// <summary>Statuses in which members may sign in to the Activity (ACT-4, ACT-6).</summary>
    public bool AllowsSignIn => Status is ActivityStatus.PendingApproval or ActivityStatus.Active or ActivityStatus.Suspended;
}
