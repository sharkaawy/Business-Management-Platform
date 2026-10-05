using System.Text.RegularExpressions;
using Bmp.Application.Abstractions;
using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Authorization;
using Bmp.Domain.Common;
using Bmp.Domain.Platform;
using Microsoft.EntityFrameworkCore;

namespace Bmp.Application.Roles;

public sealed record ListRolesQuery : IQuery<Result<IReadOnlyList<RoleView>>>;

public sealed record RoleView(
    Guid Id,
    string Code,
    string Name,
    string? NameAr,
    bool IsSystemRole,
    string? SystemRoleKey,
    decimal? MaxDiscountPercent,
    RoleStatus Status,
    int PermissionCount,
    int ActiveMembers);

public sealed record GetRoleQuery(Guid Id) : IQuery<Result<RoleDetail>>;

public sealed record RoleDetail(RoleView Role, IReadOnlyList<string> Permissions);

/// <summary>ROL-3: <c>Permissions</c> are catalogue codes (<c>Invoices.Create</c>). ROL-4: sensitive ones are ticked one by one.</summary>
public sealed record CreateRoleCommand(string Code, string Name, string? NameAr, decimal? MaxDiscountPercent, IReadOnlyList<string> Permissions)
    : ICommand<Result<Guid>>;

public sealed record UpdateRoleCommand(Guid Id, string Name, string? NameAr, decimal? MaxDiscountPercent, IReadOnlyList<string> Permissions)
    : ICommand<Result>;

/// <summary>ROL-8: a role in use is deactivated, never deleted.</summary>
public sealed record DeactivateRoleCommand(Guid Id) : ICommand<Result>;

public sealed record ActivateRoleCommand(Guid Id) : ICommand<Result>;

internal static partial class RoleRules
{
    private static readonly HashSet<string> Catalogue = [.. Permissions.All.Select(p => p.Code)];

    public static Error? ValidatePermissions(IEnumerable<string> codes)
    {
        var unknown = codes.Where(c => !Catalogue.Contains(c)).ToList();
        return unknown.Count == 0
            ? null
            : Error.Validation("ROL-3", "Errors.Roles.UnknownPermission", new Dictionary<string, string[]> { ["Permissions"] = [.. unknown] });
    }

    public static Error? ValidateDiscount(decimal? percent) =>
        percent is < 0m or > 100m ? Error.Validation("INV-8", "Errors.Roles.DiscountRange") : null;

    public static bool IsValidCode(string? code) => !string.IsNullOrWhiteSpace(code) && CodePattern().IsMatch(code.Trim());

    /// <summary>The Owner copy always holds every permission and is not editable (Permissions §3).</summary>
    public static bool IsLocked(Role role) => role.SystemRoleKey == SystemRoles.Owner;

    /// <summary>ROL-7: everyone holding the role gets a new cache key.</summary>
    public static async Task BumpHoldersAsync(IAppDbContext db, Guid roleId, CancellationToken cancellationToken)
    {
        var membershipIds = await db.Set<ActivityMembershipRole>()
            .Where(a => a.RoleId == roleId && a.RemovedAtUtc == null)
            .Select(a => a.MembershipId)
            .ToListAsync(cancellationToken);
        if (membershipIds.Count == 0)
        {
            return;
        }

        foreach (var membership in await db.Set<ActivityMembership>().Where(m => membershipIds.Contains(m.Id)).ToListAsync(cancellationToken))
        {
            membership.BumpPermissionVersion();
        }
    }

    [GeneratedRegex("^[A-Za-z][A-Za-z0-9_-]{1,29}$")]
    private static partial Regex CodePattern();
}

[RequiresPermission(Permissions.Roles.View)]
[RequiresModule(ModuleCodes.Users)]
public sealed class ListRolesHandler(IAppDbContext db) : IHandler<ListRolesQuery, Result<IReadOnlyList<RoleView>>>
{
    public async Task<Result<IReadOnlyList<RoleView>>> HandleAsync(ListRolesQuery request, CancellationToken cancellationToken = default)
    {
        var roles = await db.Set<Role>().AsNoTracking()
            .OrderByDescending(r => r.IsSystemRole).ThenBy(r => r.Name)
            .Select(r => new
            {
                r.Id, r.Code, r.Name, r.NameAr, r.IsSystemRole, r.SystemRoleKey, r.MaxDiscountPercent, r.Status,
                Permissions = r.Permissions.Count,
            })
            .ToListAsync(cancellationToken);

        var holders = (await (from a in db.Set<ActivityMembershipRole>().AsNoTracking()
                              join m in db.Set<ActivityMembership>().AsNoTracking() on a.MembershipId equals m.Id
                              where a.RemovedAtUtc == null && m.Status == MembershipStatus.Active
                              group a by a.RoleId into g
                              select new { RoleId = g.Key, Count = g.Count() }).ToListAsync(cancellationToken))
            .ToDictionary(x => x.RoleId, x => x.Count);

        IReadOnlyList<RoleView> views =
        [
            .. roles.Select(r => new RoleView(
                r.Id, r.Code, r.Name, r.NameAr, r.IsSystemRole, r.SystemRoleKey, r.MaxDiscountPercent, r.Status,
                r.Permissions, holders.GetValueOrDefault(r.Id))),
        ];
        return Result.Success(views);
    }
}

[RequiresPermission(Permissions.Roles.View)]
[RequiresModule(ModuleCodes.Users)]
public sealed class GetRoleHandler(IAppDbContext db) : IHandler<GetRoleQuery, Result<RoleDetail>>
{
    public async Task<Result<RoleDetail>> HandleAsync(GetRoleQuery request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var role = await db.Set<Role>().AsNoTracking().Include(r => r.Permissions).SingleOrDefaultAsync(r => r.Id == request.Id, cancellationToken);
        if (role is null)
        {
            return Error.NotFound("ROL-1", "Errors.Roles.NotFound");
        }

        var holders = await db.Set<ActivityMembershipRole>()
            .CountAsync(a => a.RoleId == role.Id && a.RemovedAtUtc == null, cancellationToken);
        return new RoleDetail(
            new RoleView(role.Id, role.Code, role.Name, role.NameAr, role.IsSystemRole, role.SystemRoleKey, role.MaxDiscountPercent, role.Status, role.Permissions.Count, holders),
            [.. role.Permissions.Select(p => p.PermissionCode).Order()]);
    }
}

[RequiresPermission(Permissions.Roles.Manage)]
[RequiresModule(ModuleCodes.Users)]
public sealed class CreateRoleHandler(IAppDbContext db, IAuditWriter audit) : IHandler<CreateRoleCommand, Result<Guid>>
{
    public async Task<Result<Guid>> HandleAsync(CreateRoleCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!RoleRules.IsValidCode(request.Code) || string.IsNullOrWhiteSpace(request.Name))
        {
            return Error.Validation("ROL-3", "Errors.Validation");
        }

        var invalid = RoleRules.ValidatePermissions(request.Permissions) ?? RoleRules.ValidateDiscount(request.MaxDiscountPercent);
        if (invalid is not null)
        {
            return invalid;
        }

        var code = request.Code.Trim();
        if (await db.Set<Role>().AnyAsync(r => r.Code == code, cancellationToken))
        {
            return Error.Conflict("ROL-3", "Errors.Roles.CodeTaken");
        }

        var role = Role.CreateCustom(code, request.Name, request.NameAr, request.MaxDiscountPercent);
        foreach (var permission in request.Permissions.Distinct())
        {
            role.Grant(permission);
        }

        db.Set<Role>().Add(role);
        // The entity entry "Role.Created" is written automatically; this one records what it was granted.
        audit.Record("Role.PermissionsChanged", nameof(Role), role.Id.ToString(), newValues: new { role.Code, Permissions = request.Permissions.Distinct().Order() });
        await db.SaveChangesAsync(cancellationToken);
        return role.Id;
    }
}

[RequiresPermission(Permissions.Roles.Manage)]
[RequiresModule(ModuleCodes.Users)]
public sealed class UpdateRoleHandler(IAppDbContext db, IAuditWriter audit) : IHandler<UpdateRoleCommand, Result>
{
    public async Task<Result> HandleAsync(UpdateRoleCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (string.IsNullOrWhiteSpace(request.Name))
        {
            return Error.Validation("ROL-3", "Errors.Validation");
        }

        var invalid = RoleRules.ValidatePermissions(request.Permissions) ?? RoleRules.ValidateDiscount(request.MaxDiscountPercent);
        if (invalid is not null)
        {
            return invalid;
        }

        var role = await db.Set<Role>().Include(r => r.Permissions).SingleOrDefaultAsync(r => r.Id == request.Id, cancellationToken);
        if (role is null)
        {
            return Error.NotFound("ROL-1", "Errors.Roles.NotFound");
        }

        if (RoleRules.IsLocked(role))
        {
            return Error.BusinessRule("ROL-2", "Errors.Roles.OwnerRoleLocked");
        }

        var before = role.Permissions.Select(p => p.PermissionCode).Order().ToList();
        var wanted = request.Permissions.Distinct().ToHashSet();
        var changed = role.Update(request.Name, request.NameAr, request.MaxDiscountPercent);
        foreach (var removed in before.Where(p => !wanted.Contains(p)))
        {
            changed |= role.Revoke(removed);
        }

        foreach (var added in wanted.Where(p => !before.Contains(p)))
        {
            changed |= role.Grant(added);
        }

        if (!changed)
        {
            return Result.Success();
        }

        await RoleRules.BumpHoldersAsync(db, role.Id, cancellationToken);
        audit.Record(
            "Role.PermissionsChanged", nameof(Role), role.Id.ToString(),
            new { Permissions = before }, new { Permissions = wanted.Order() });
        await db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}

[RequiresPermission(Permissions.Roles.Manage)]
[RequiresModule(ModuleCodes.Users)]
public sealed class DeactivateRoleHandler(IAppDbContext db, IAuditWriter audit) : IHandler<DeactivateRoleCommand, Result>
{
    public async Task<Result> HandleAsync(DeactivateRoleCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var role = await db.Set<Role>().SingleOrDefaultAsync(r => r.Id == request.Id, cancellationToken);
        if (role is null)
        {
            return Error.NotFound("ROL-1", "Errors.Roles.NotFound");
        }

        if (RoleRules.IsLocked(role))
        {
            return Error.BusinessRule("ROL-2", "Errors.Roles.OwnerRoleLocked");
        }

        if (role.Status == RoleStatus.Inactive)
        {
            return Result.Success();
        }

        role.Deactivate();
        await RoleRules.BumpHoldersAsync(db, role.Id, cancellationToken);
        audit.Record("Role.Deactivated", nameof(Role), role.Id.ToString());
        await db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}

[RequiresPermission(Permissions.Roles.Manage)]
[RequiresModule(ModuleCodes.Users)]
public sealed class ActivateRoleHandler(IAppDbContext db, IAuditWriter audit) : IHandler<ActivateRoleCommand, Result>
{
    public async Task<Result> HandleAsync(ActivateRoleCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var role = await db.Set<Role>().SingleOrDefaultAsync(r => r.Id == request.Id, cancellationToken);
        if (role is null)
        {
            return Error.NotFound("ROL-1", "Errors.Roles.NotFound");
        }

        if (role.Status == RoleStatus.Active)
        {
            return Result.Success();
        }

        role.Activate();
        await RoleRules.BumpHoldersAsync(db, role.Id, cancellationToken);
        audit.Record("Role.Activated", nameof(Role), role.Id.ToString());
        await db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}
