using Bmp.Application.Abstractions;
using Microsoft.AspNetCore.Http;

namespace Bmp.Infrastructure.Tenancy;

/// <summary>
/// Scoped tenant holder. Inside an HTTP request the Activity comes from the signed-in user's claims only,
/// never from the route, query, headers or body (ISO-2, AR-20). Jobs and webhooks open it explicitly through
/// <see cref="Begin"/> (AR-22). Scopes do not nest: one request, one Activity.
/// </summary>
internal sealed class TenantContext(IHttpContextAccessor? httpContextAccessor = null) : ITenantContext, ITenantScope
{
    private Guid? _scoped;
    private bool _platform;
    private IReadOnlySet<Guid>? _branches;

    public bool HasTenant => Resolve().HasValue;

    public Guid ActivityId => Resolve() ?? throw new TenantContextMissingException();

    public bool IsPlatformOperation => _platform;

    public IReadOnlySet<Guid>? AccessibleBranchIds => _branches;

    public void RestrictBranches(IReadOnlySet<Guid>? branchIds) => _branches = branchIds;

    public IDisposable Begin(Guid activityId) => Open(activityId, platform: false);

    public IDisposable BeginPlatform(Guid activityId) => Open(activityId, platform: true);

    private Closer Open(Guid activityId, bool platform)
    {
        if (activityId == Guid.Empty)
        {
            throw new ArgumentException("ActivityId cannot be empty.", nameof(activityId));
        }

        // An explicit scope is server code choosing the Activity (a Platform Admin operation, an invitation token, a job),
        // so it takes precedence over the signed-in user's Activity claim: a user who belongs to an Activity can still
        // register another, accept an invitation, or, as a Platform Admin, manage any Activity. Scopes never nest.
        if (_scoped.HasValue)
        {
            throw new InvalidOperationException("A tenant context is already open in this scope.");
        }

        _scoped = activityId;
        _platform = platform;
        return new Closer(this);
    }

    private Guid? Resolve()
    {
        if (_scoped.HasValue)
        {
            return _scoped;
        }

        var value = httpContextAccessor?.HttpContext?.User.FindFirst(BmpClaims.ActivityId)?.Value;
        return Guid.TryParse(value, out var id) && id != Guid.Empty ? id : null;
    }

    private sealed class Closer(TenantContext owner) : IDisposable
    {
        private bool _disposed;

        public void Dispose()
        {
            if (!_disposed)
            {
                owner._scoped = null;
                owner._platform = false;
                owner._branches = null;
                _disposed = true;
            }
        }
    }
}
