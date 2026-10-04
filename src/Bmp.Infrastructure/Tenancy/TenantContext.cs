using Bmp.Application.Abstractions;

namespace Bmp.Infrastructure.Tenancy;

/// <summary>
/// Scoped tenant holder. Set from claims by the hosts (Phase 1.5) or opened explicitly by jobs and
/// webhooks through <see cref="Begin"/> (AR-22). Scopes do not nest: one request, one Activity (ISO-2).
/// </summary>
internal sealed class TenantContext : ITenantContext, ITenantScope
{
    private Guid? _activityId;

    public bool HasTenant => _activityId.HasValue;

    public Guid ActivityId => _activityId ?? throw new TenantContextMissingException();

    public IDisposable Begin(Guid activityId)
    {
        if (activityId == Guid.Empty)
        {
            throw new ArgumentException("ActivityId cannot be empty.", nameof(activityId));
        }

        if (_activityId.HasValue)
        {
            throw new InvalidOperationException("A tenant context is already open in this scope.");
        }

        _activityId = activityId;
        return new Closer(this);
    }

    private sealed class Closer(TenantContext owner) : IDisposable
    {
        private bool _disposed;

        public void Dispose()
        {
            if (!_disposed)
            {
                owner._activityId = null;
                _disposed = true;
            }
        }
    }
}
