using Bmp.Application.Abstractions;
using Bmp.Domain.Platform;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace Bmp.Infrastructure.Authorization;

/// <summary>
/// Reads the membership on every request (so deactivation bites on the next request, USR-5) and caches the
/// computed permission set by (Activity, user, PermissionVersion). Anything that can change the set bumps the
/// version, which makes the old cache entry unreachable (ROL-7, R5).
/// </summary>
internal sealed class PermissionService(
    IAppDbContext db,
    ITenantContext tenant,
    ICurrentUser user,
    IMemoryCache cache) : IPermissionService
{
    private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(30);

    public async Task<MemberAccess?> GetAccessAsync(CancellationToken cancellationToken = default)
    {
        var userId = user.UserId;
        var membership = await db.Set<ActivityMembership>()
            .Where(m => m.UserId == userId && m.Status == MembershipStatus.Active)
            .Select(m => new { m.Id, m.IsOwner, m.PermissionVersion, m.BranchScope })
            .SingleOrDefaultAsync(cancellationToken);

        if (membership is null)
        {
            return null;
        }

        var key = (tenant.ActivityId, userId, membership.PermissionVersion);
        if (cache.TryGetValue(key, out MemberAccess? cached) && cached is not null)
        {
            return cached;
        }

        var (permissions, modules) = await LoadAsync(membership.Id, cancellationToken);
        var branches = membership.IsOwner || membership.BranchScope == BranchScope.All ? null : await LoadBranchesAsync(membership.Id, cancellationToken);
        var access = new MemberAccess(membership.Id, membership.IsOwner, membership.PermissionVersion, permissions, modules, branches);
        cache.Set(key, access, Lifetime);
        return access;
    }

    /// <summary>BRN-3: Owner and scope All see every branch (null); an Assigned member sees only the branches listed for them.</summary>
    private async Task<IReadOnlySet<Guid>> LoadBranchesAsync(Guid membershipId, CancellationToken cancellationToken) =>
        (await db.Set<ActivityMembershipBranch>().Where(a => a.MembershipId == membershipId).Select(a => a.BranchId).ToListAsync(cancellationToken)).ToHashSet();

    private async Task<(HashSet<string> Permissions, HashSet<string> Modules)> LoadAsync(Guid membershipId, CancellationToken cancellationToken)
    {
        var granted = await (
                from assignment in db.Set<ActivityMembershipRole>()
                where assignment.MembershipId == membershipId && assignment.RemovedAtUtc == null
                join role in db.Set<Role>() on assignment.RoleId equals role.Id
                where role.Status == RoleStatus.Active
                from grant in db.Set<RolePermission>()
                where grant.RoleId == role.Id
                select grant.PermissionCode)
            .Distinct()
            .ToListAsync(cancellationToken);

        var enabledModules = await db.Set<ActivityModule>()
            .Where(m => m.IsEnabled)
            .Select(m => m.ModuleCode)
            .ToListAsync(cancellationToken);

        var moduleOf = Application.Authorization.Permissions.All.ToDictionary(p => p.Code, p => p.ModuleCode);
        var permissions = granted
            .Where(code => moduleOf.TryGetValue(code, out var module) && enabledModules.Contains(module))
            .ToHashSet(StringComparer.Ordinal);
        return (permissions, enabledModules.ToHashSet(StringComparer.Ordinal));
    }
}
