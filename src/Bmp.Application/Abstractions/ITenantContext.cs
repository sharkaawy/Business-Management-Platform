namespace Bmp.Application.Abstractions;

/// <summary>
/// The Activity the current request or job runs under (ISO-2, ISO-6). Resolved from claims for users
/// (AR-20) or opened explicitly with <see cref="ITenantScope"/> for jobs and webhooks (AR-22).
/// </summary>
public interface ITenantContext
{
    bool HasTenant { get; }

    /// <summary>Throws <see cref="TenantContextMissingException"/> when <see cref="HasTenant"/> is false.</summary>
    Guid ActivityId { get; }
}

/// <summary>Opens a tenant context for code that has no signed-in user (AR-22).</summary>
public interface ITenantScope
{
    IDisposable Begin(Guid activityId);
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
