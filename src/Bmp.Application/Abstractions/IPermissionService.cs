namespace Bmp.Application.Abstractions;

/// <summary>The signed-in member's access inside the current Activity (ROL-1, ROL-2, USR-5).</summary>
public interface IPermissionService
{
    /// <summary>Null when the user has no active membership in the current Activity.</summary>
    Task<MemberAccess?> GetAccessAsync(CancellationToken cancellationToken = default);
}

/// <summary>Effective permissions: union of active roles, limited to enabled modules. Owners are not special here (P-2).</summary>
public sealed record MemberAccess(
    Guid MembershipId,
    bool IsOwner,
    int PermissionVersion,
    IReadOnlySet<string> Permissions)
{
    public bool Has(string permission) => Permissions.Contains(permission);
}
