using Bmp.Domain.Common;

namespace Bmp.Domain.Platform;

public enum RoleStatus
{
    Active,
    Inactive,
}

/// <summary>
/// An Activity role (ERD §3.6, Rules §2.2). System roles are per-Activity copies of the platform templates:
/// editable, never deletable. A change to a role's permissions must bump <c>PermissionVersion</c> on every
/// membership holding it (ROL-7); the Application service does that in the same transaction.
/// </summary>
public sealed class Role : TenantEntity, IHasRowVersion, IAudited
{
    private readonly List<RolePermission> _permissions = [];

    private Role()
    {
        Code = Name = string.Empty;
    }

    public string Code { get; private set; }

    public string Name { get; private set; }

    public string? NameAr { get; private set; }

    public bool IsSystemRole { get; private set; }

    /// <summary>Template key for system roles (Owner, Manager, …).</summary>
    public string? SystemRoleKey { get; private set; }

    /// <summary>Discount limit (INV-8). NULL = unlimited.</summary>
    public decimal? MaxDiscountPercent { get; private set; }

    public RoleStatus Status { get; private set; }

    public IReadOnlyCollection<RolePermission> Permissions => _permissions;

    public byte[] RowVersion { get; private set; } = [];

    public static Role CreateCustom(string code, string name, string? nameAr, decimal? maxDiscountPercent) =>
        Create(code, name, nameAr, maxDiscountPercent, systemRoleKey: null);

    public static Role CreateSystem(string systemRoleKey, string name, string? nameAr, decimal? maxDiscountPercent) =>
        Create(systemRoleKey, name, nameAr, maxDiscountPercent, systemRoleKey);

    public bool Grants(string permissionCode) => _permissions.Any(p => p.PermissionCode == permissionCode);

    /// <summary>Returns true when the set changed.</summary>
    public bool Grant(string permissionCode)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(permissionCode);
        if (Grants(permissionCode))
        {
            return false;
        }

        _permissions.Add(new RolePermission(Id, permissionCode));
        return true;
    }

    /// <summary>Returns true when the set changed.</summary>
    public bool Revoke(string permissionCode)
    {
        var existing = _permissions.FirstOrDefault(p => p.PermissionCode == permissionCode);
        return existing is not null && _permissions.Remove(existing);
    }

    /// <summary>Renames and re-limits the role. Returns true when something changed.</summary>
    public bool Update(string name, string? nameAr, decimal? maxDiscountPercent)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (maxDiscountPercent is < 0m or > 100m)
        {
            throw new DomainException($"Discount limit must be between 0 and 100 ({maxDiscountPercent}).");
        }

        var changed = Name != name.Trim() || NameAr != nameAr?.Trim() || MaxDiscountPercent != maxDiscountPercent;
        Name = name.Trim();
        NameAr = nameAr?.Trim();
        MaxDiscountPercent = maxDiscountPercent;
        return changed;
    }

    /// <summary>ROL-8: a role in use is deactivated, not deleted.</summary>
    public void Deactivate() => Status = RoleStatus.Inactive;

    public void Activate() => Status = RoleStatus.Active;

    private static Role Create(string code, string name, string? nameAr, decimal? maxDiscountPercent, string? systemRoleKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(code);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (maxDiscountPercent is < 0m or > 100m)
        {
            throw new DomainException($"Discount limit must be between 0 and 100 ({maxDiscountPercent}).");
        }

        return new Role
        {
            Code = code.Trim(),
            Name = name.Trim(),
            NameAr = nameAr?.Trim(),
            MaxDiscountPercent = maxDiscountPercent,
            IsSystemRole = systemRoleKey is not null,
            SystemRoleKey = systemRoleKey,
            Status = RoleStatus.Active,
        };
    }
}

/// <summary>ERD §3.6. Configuration, not history: a revoke removes the row (the role's audit entry records it).</summary>
public sealed class RolePermission : TenantEntity
{
    private RolePermission()
    {
        PermissionCode = string.Empty;
    }

    internal RolePermission(Guid roleId, string permissionCode)
    {
        RoleId = roleId;
        PermissionCode = permissionCode;
    }

    public Guid RoleId { get; private set; }

    public string PermissionCode { get; private set; }
}
