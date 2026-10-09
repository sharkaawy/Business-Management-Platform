namespace Bmp.Application.Abstractions;

/// <summary>
/// The Activity the current request or job runs under (ISO-2, ISO-6). Resolved from claims for users
/// (AR-20) or opened explicitly with <see cref="ITenantScope"/> for jobs and webhooks (AR-22).
/// </summary>
public interface ITenantContext
{
    bool HasTenant { get; }

    /// <summary>
    /// True inside a Platform Admin operation or a job that was opened with <see cref="ITenantScope.BeginPlatform"/>:
    /// those may write to a suspended Activity (ACT-6), because they are how it gets reactivated or renewed.
    /// </summary>
    bool IsPlatformOperation { get; }

    /// <summary>Throws <see cref="TenantContextMissingException"/> when <see cref="HasTenant"/> is false.</summary>
    Guid ActivityId { get; }

    /// <summary>
    /// BRN-3, BRN-4: the branches the signed-in member may use; null = all (an Owner, scope All, a job or a Platform Admin operation).
    /// Set once per request by the authorization step. Branch-scoped documents are filtered by it.
    /// </summary>
    IReadOnlySet<Guid>? AccessibleBranchIds => null;
}

/// <summary>Opens a tenant context for code that has no signed-in user (AR-22).</summary>
public interface ITenantScope
{
    /// <summary>Limits this scope to the member's branches (BRN-4); null lifts the limit.</summary>
    void RestrictBranches(IReadOnlySet<Guid>? branchIds);

    IDisposable Begin(Guid activityId);

    /// <summary>Opens the scope for a Platform Admin operation or a job; see <see cref="ITenantContext.IsPlatformOperation"/>.</summary>
    IDisposable BeginPlatform(Guid activityId);
}

/// <summary>
/// A write was attempted on an Activity that is not writable: suspended, cancelled, archived or rejected (ACT-6).
/// The single enforcement point is <c>AppDbContext.SaveChanges</c>; hosts map this to 403 <c>ACTIVITY_READ_ONLY</c>.
/// </summary>
public sealed class ActivityReadOnlyException : InvalidOperationException
{
    public ActivityReadOnlyException()
        : base("The Activity is read-only. Create, update and post operations are blocked (ACT-6).")
    {
    }

    public ActivityReadOnlyException(string message)
        : base(message)
    {
    }

    public ActivityReadOnlyException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>Tenant data was touched without a tenant context: fail closed (ISO-1, R1).</summary>
public sealed class TenantContextMissingException : InvalidOperationException
{
    public TenantContextMissingException()
        : base("No Activity context. Tenant data can only be read or written inside a tenant context.")
    {
    }

    public TenantContextMissingException(string message)
        : base(message)
    {
    }

    public TenantContextMissingException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

public static class TenantContextBranchExtensions
{
    /// <summary>BRN-4: true when the current member may create and view documents in <paramref name="branchId"/>.</summary>
    public static bool CanAccessBranch(this ITenantContext tenant, Guid branchId)
    {
        ArgumentNullException.ThrowIfNull(tenant);
        return tenant.AccessibleBranchIds is null || tenant.AccessibleBranchIds.Contains(branchId);
    }
}
