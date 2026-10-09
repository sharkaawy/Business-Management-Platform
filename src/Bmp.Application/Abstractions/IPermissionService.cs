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
    IReadOnlySet<string> Permissions,
    IReadOnlySet<string> EnabledModules,
    IReadOnlySet<Guid>? BranchIds = null)
{
    /// <summary>BRN-3: null means every branch (Owner or scope All); otherwise only the assigned ones.</summary>
    public bool CanAccessBranch(Guid branchId) => BranchIds is null || BranchIds.Contains(branchId);

    public bool Has(string permission) => Permissions.Contains(permission);

    public bool HasModule(string moduleCode) => EnabledModules.Contains(moduleCode);

    /// <summary>
    /// Navigation: show an entry only when its module is enabled (PLN-6, M-3) and, if it names one, the member holds the
    /// permission. Hiding is a convenience; the server checks again on every call (ROL-6).
    /// </summary>
    public bool IsVisible(string moduleCode, string? permission = null) =>
        HasModule(moduleCode) && (permission is null || Has(permission));
}
