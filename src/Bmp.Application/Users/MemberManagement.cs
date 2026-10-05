using System.Net.Mail;
using Bmp.Application.Abstractions;
using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Authorization;
using Bmp.Application.Invitations;
using Bmp.Application.Limits;
using Bmp.Application.Querying;
using Bmp.Domain.Common;
using Bmp.Domain.Platform;
using Microsoft.EntityFrameworkCore;

namespace Bmp.Application.Users;

public sealed record ListMembersQuery(int Page = 1, int PageSize = PageRequest.DefaultPageSize) : IQuery<Result<PagedResult<MemberView>>>;

public sealed record MemberView(
    Guid MembershipId,
    Guid UserId,
    string FullName,
    string Email,
    MembershipStatus Status,
    bool IsOwner,
    bool IsPrimaryOwner,
    BranchScope BranchScope,
    IReadOnlyList<string> Roles,
    IReadOnlyList<string> Branches);

public sealed record ListInvitationsQuery : IQuery<Result<IReadOnlyList<InvitationView>>>;

public sealed record InvitationView(Guid Id, string Email, InvitationStatus Status, DateTime ExpiresAtUtc, BranchScope BranchScope, IReadOnlyList<string> Roles);

/// <summary>USR-4: the token is shown once to the inviter, who passes it on. Email delivery arrives with the outbox.</summary>
public sealed record InviteMemberCommand(string Email, IReadOnlyList<Guid> RoleIds, BranchScope BranchScope) : ICommand<Result<InvitationLink>>;

public sealed record InvitationLink(string Token, DateTime ExpiresAtUtc);

public sealed record RevokeInvitationCommand(Guid Id) : ICommand<Result>;

public sealed record ChangeMemberRolesCommand(Guid MembershipId, IReadOnlyList<Guid> RoleIds) : ICommand<Result>;

public sealed record SetMemberBranchScopeCommand(Guid MembershipId, BranchScope BranchScope) : ICommand<Result>;

public sealed record DeactivateMemberCommand(Guid MembershipId) : ICommand<Result>;

public sealed record ReactivateMemberCommand(Guid MembershipId) : ICommand<Result>;

/// <summary>[CONFIG] <c>Invite.ExpiryDays</c> (USR-4). A managed setting arrives with the settings module.</summary>
public static class InvitationDefaults
{
    public const int ExpiryDays = 7;
}

internal static class MemberRules
{
    /// <summary>P-2: only an Owner manages Owners.</summary>
    public static Error? OwnerOnly(ActivityMembership target, MemberAccess caller) =>
        target.IsOwner && !caller.IsOwner ? Error.Forbidden("ROL-6", "Errors.Users.OnlyOwnersManageOwners") : null;

    /// <summary>The Owner role is the Primary Owner's; further owners come from ownership transfer (USR-3), not role assignment.</summary>
    public static async Task<(IReadOnlyList<Role>? Roles, Error? Error)> ResolveRolesAsync(
        IAppDbContext db, IReadOnlyList<Guid> roleIds, bool allowOwnerRole, CancellationToken cancellationToken)
    {
        var ids = roleIds.Distinct().ToList();
        if (ids.Count == 0)
        {
            return (null, Error.Validation("ROL-1", "Errors.Roles.AtLeastOne"));
        }

        var roles = await db.Set<Role>().Where(r => ids.Contains(r.Id) && r.Status == RoleStatus.Active).ToListAsync(cancellationToken);
        if (roles.Count != ids.Count)
        {
            return (null, Error.NotFound("ROL-1", "Errors.Roles.NotFound"));
        }

        if (!allowOwnerRole && roles.Any(r => r.SystemRoleKey == SystemRoles.Owner))
        {
            return (null, Error.BusinessRule("USR-3", "Errors.Roles.OwnerRoleReserved"));
        }

        return (roles, null);
    }
}

[RequiresPermission(Permissions.Users.View)]
[RequiresModule(ModuleCodes.Users)]
public sealed class ListMembersHandler(IAppDbContext db, IUserDirectory directory)
    : IHandler<ListMembersQuery, Result<PagedResult<MemberView>>>
{
    public async Task<Result<PagedResult<MemberView>>> HandleAsync(ListMembersQuery request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var page = await db.Set<ActivityMembership>().AsNoTracking()
            .OrderByDescending(m => m.IsPrimaryOwner).ThenBy(m => m.CreatedAtUtc)
            .ToPagedAsync(
                m => new { m.Id, m.UserId, m.Status, m.IsOwner, m.IsPrimaryOwner, m.BranchScope },
                new PageRequest(request.Page, request.PageSize),
                cancellationToken);

        var ids = page.Items.Select(m => m.Id).ToList();
        var roleNames = (await (from assignment in db.Set<ActivityMembershipRole>().AsNoTracking()
                                where ids.Contains(assignment.MembershipId) && assignment.RemovedAtUtc == null
                                join role in db.Set<Role>().AsNoTracking() on assignment.RoleId equals role.Id
                                orderby role.Name
                                select new { assignment.MembershipId, role.Name }).ToListAsync(cancellationToken))
            .ToLookup(x => x.MembershipId, x => x.Name);
        var branchNames = (await (from assigned in db.Set<ActivityMembershipBranch>().AsNoTracking()
                                  where ids.Contains(assigned.MembershipId)
                                  join branch in db.Set<Bmp.Domain.Core.Branch>().AsNoTracking() on assigned.BranchId equals branch.Id
                                  orderby branch.Name
                                  select new { assigned.MembershipId, branch.Name }).ToListAsync(cancellationToken))
            .ToLookup(x => x.MembershipId, x => x.Name);
        var users = await directory.GetAsync(page.Items.Select(m => m.UserId), cancellationToken);

        var items = page.Items.Select(m => new MemberView(
            m.Id,
            m.UserId,
            users.TryGetValue(m.UserId, out var u) ? u.FullName : string.Empty,
            users.TryGetValue(m.UserId, out var v) ? v.Email : string.Empty,
            m.Status,
            m.IsOwner,
            m.IsPrimaryOwner,
            m.BranchScope,
            [.. roleNames[m.Id]],
            [.. branchNames[m.Id]])).ToList();
        return new PagedResult<MemberView>(items, page.Page, page.PageSize, page.TotalCount);
    }
}

[RequiresPermission(Permissions.Users.View)]
[RequiresModule(ModuleCodes.Users)]
public sealed class ListInvitationsHandler(IAppDbContext db, IClock clock)
    : IHandler<ListInvitationsQuery, Result<IReadOnlyList<InvitationView>>>
{
    public async Task<Result<IReadOnlyList<InvitationView>>> HandleAsync(ListInvitationsQuery request, CancellationToken cancellationToken = default)
    {
        var now = clock.UtcNow.UtcDateTime;
        var invitations = await db.Set<Invitation>().AsNoTracking().Include(i => i.Roles).OrderByDescending(i => i.CreatedAtUtc).ToListAsync(cancellationToken);
        var roleNames = await db.Set<Role>().AsNoTracking().ToDictionaryAsync(r => r.Id, r => r.Name, cancellationToken);

        IReadOnlyList<InvitationView> views =
        [
            .. invitations.Select(i => new InvitationView(
                i.Id,
                i.Email,
                i.Status == InvitationStatus.Pending && i.ExpiresAtUtc <= now ? InvitationStatus.Expired : i.Status,
                i.ExpiresAtUtc,
                i.BranchScope,
                [.. i.Roles.Select(r => roleNames.GetValueOrDefault(r.RoleId, string.Empty))])),
        ];
        return Result.Success(views);
    }
}

[RequiresPermission(Permissions.Users.Manage)]
[RequiresModule(ModuleCodes.Users)]
public sealed class InviteMemberHandler(IAppDbContext db, ITenantContext tenant, IClock clock, IUserDirectory directory, IAuditWriter audit)
    : IHandler<InviteMemberCommand, Result<InvitationLink>>
{
    public async Task<Result<InvitationLink>> HandleAsync(InviteMemberCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!IsEmail(request.Email))
        {
            return Error.Validation("USR-4", "Errors.Validation", new Dictionary<string, string[]> { ["Email"] = ["Errors.Auth.InvalidEmail"] });
        }

        var (roles, error) = await MemberRules.ResolveRolesAsync(db, request.RoleIds, allowOwnerRole: false, cancellationToken);
        if (error is not null)
        {
            return error;
        }

        var normalized = Invitation.NormalizeEmail(request.Email);
        var now = clock.UtcNow.UtcDateTime;
        if (await db.Set<Invitation>().AnyAsync(i => i.Email == normalized && i.Status == InvitationStatus.Pending && i.ExpiresAtUtc > now, cancellationToken))
        {
            return Error.Conflict("USR-4", "Errors.Invitations.AlreadyPending");
        }

        if (await directory.FindIdByEmailAsync(request.Email, cancellationToken) is { } existingUser
            && await db.Set<ActivityMembership>().AnyAsync(m => m.UserId == existingUser && m.Status == MembershipStatus.Active, cancellationToken))
        {
            return Error.Conflict("USR-4", "Errors.Invitations.AlreadyMember");
        }

        var (token, hash) = InvitationTokens.Generate(tenant.ActivityId);
        var expires = now.AddDays(InvitationDefaults.ExpiryDays);
        var invitation = Invitation.Create(request.Email, hash, expires, request.BranchScope, [.. roles!.Select(r => r.Id)]);

        // An expired pending invitation for the same address would collide with the unique pending index: retire it.
        foreach (var stale in await db.Set<Invitation>().Where(i => i.Email == normalized && i.Status == InvitationStatus.Pending).ToListAsync(cancellationToken))
        {
            stale.Revoke();
        }

        db.Set<Invitation>().Add(invitation);
        audit.Record("Invitation.Created", nameof(Invitation), invitation.Id.ToString(), newValues: new { invitation.Email, Roles = roles!.Select(r => r.Code) });
        await db.SaveChangesAsync(cancellationToken);
        return new InvitationLink(token, expires);
    }

    private static bool IsEmail(string? value) =>
        !string.IsNullOrWhiteSpace(value) && MailAddress.TryCreate(value.Trim(), out var address) && address.Address == value.Trim();
}

[RequiresPermission(Permissions.Users.Manage)]
[RequiresModule(ModuleCodes.Users)]
public sealed class RevokeInvitationHandler(IAppDbContext db, IAuditWriter audit) : IHandler<RevokeInvitationCommand, Result>
{
    public async Task<Result> HandleAsync(RevokeInvitationCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var invitation = await db.Set<Invitation>().SingleOrDefaultAsync(i => i.Id == request.Id, cancellationToken);
        if (invitation is null)
        {
            return Error.NotFound("USR-4", "Errors.Invitations.NotFound");
        }

        var result = invitation.Revoke();
        if (result.IsFailure)
        {
            return result;
        }

        audit.Record("Invitation.Revoked", nameof(Invitation), invitation.Id.ToString());
        await db.SaveChangesAsync(cancellationToken);
        return result;
    }
}

[RequiresPermission(Permissions.Users.Manage)]
[RequiresModule(ModuleCodes.Users)]
public sealed class ChangeMemberRolesHandler(IAppDbContext db, IPermissionService permissions, IClock clock, ICurrentUser user, IAuditWriter audit)
    : IHandler<ChangeMemberRolesCommand, Result>
{
    public async Task<Result> HandleAsync(ChangeMemberRolesCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var membership = await db.Set<ActivityMembership>().Include(m => m.Roles).SingleOrDefaultAsync(m => m.Id == request.MembershipId, cancellationToken);
        var caller = await permissions.GetAccessAsync(cancellationToken);
        if (membership is null || caller is null)
        {
            return Error.NotFound("USR-1", "Errors.Users.NotFound");
        }

        if (MemberRules.OwnerOnly(membership, caller) is { } forbidden)
        {
            return forbidden;
        }

        var keepsOwnerRole = membership.IsOwner;
        var (wanted, error) = await MemberRules.ResolveRolesAsync(db, request.RoleIds, allowOwnerRole: keepsOwnerRole, cancellationToken);
        if (error is not null)
        {
            return error;
        }

        var wantedIds = wanted!.Select(r => r.Id).ToHashSet();
        var ownerRoleId = await db.Set<Role>().Where(r => r.SystemRoleKey == SystemRoles.Owner).Select(r => (Guid?)r.Id).FirstOrDefaultAsync(cancellationToken);
        if (membership.IsOwner && ownerRoleId is { } owner && !wantedIds.Contains(owner))
        {
            return Error.BusinessRule("USR-2", "Errors.Users.OwnerKeepsOwnerRole");
        }

        var now = clock.UtcNow.UtcDateTime;
        var current = membership.ActiveRoleIds.ToHashSet();
        foreach (var roleId in current.Except(wantedIds))
        {
            membership.RemoveRole(roleId, now, user.UserId);
        }

        foreach (var roleId in wantedIds.Except(current))
        {
            membership.AssignRole(roleId, now, user.UserId);
        }

        audit.Record(
            "Member.RolesChanged", nameof(ActivityMembership), membership.Id.ToString(),
            new { Roles = current }, new { Roles = wantedIds });
        await db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}

[RequiresPermission(Permissions.Users.Manage)]
[RequiresModule(ModuleCodes.Users)]
public sealed class SetMemberBranchScopeHandler(IAppDbContext db, IPermissionService permissions, IAuditWriter audit)
    : IHandler<SetMemberBranchScopeCommand, Result>
{
    public async Task<Result> HandleAsync(SetMemberBranchScopeCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var membership = await db.Set<ActivityMembership>().SingleOrDefaultAsync(m => m.Id == request.MembershipId, cancellationToken);
        var caller = await permissions.GetAccessAsync(cancellationToken);
        if (membership is null || caller is null)
        {
            return Error.NotFound("USR-1", "Errors.Users.NotFound");
        }

        if (MemberRules.OwnerOnly(membership, caller) is { } forbidden)
        {
            return forbidden;
        }

        var before = membership.BranchScope;
        var result = membership.ChangeBranchScope(request.BranchScope);
        if (result.IsFailure)
        {
            return result;
        }

        if (request.BranchScope == BranchScope.All)
        {
            // BRN-3: "All branches" has no assignment list; keeping the old rows would revive them if the scope changed back.
            foreach (var old in await db.Set<ActivityMembershipBranch>().Where(a => a.MembershipId == membership.Id).ToListAsync(cancellationToken))
            {
                db.Set<ActivityMembershipBranch>().Remove(old);
            }

            membership.SetDefaultBranch(null);
        }

        audit.Record("Member.BranchScopeChanged", nameof(ActivityMembership), membership.Id.ToString(), new { BranchScope = before }, new { request.BranchScope });
        await db.SaveChangesAsync(cancellationToken);
        return result;
    }
}

[RequiresPermission(Permissions.Users.Manage)]
[RequiresModule(ModuleCodes.Users)]
public sealed class DeactivateMemberHandler(IAppDbContext db, IPermissionService permissions, IClock clock, ICurrentUser user, IAuditWriter audit)
    : IHandler<DeactivateMemberCommand, Result>
{
    public async Task<Result> HandleAsync(DeactivateMemberCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var membership = await db.Set<ActivityMembership>().SingleOrDefaultAsync(m => m.Id == request.MembershipId, cancellationToken);
        var caller = await permissions.GetAccessAsync(cancellationToken);
        if (membership is null || caller is null)
        {
            return Error.NotFound("USR-1", "Errors.Users.NotFound");
        }

        if (membership.Id == caller.MembershipId)
        {
            return Error.BusinessRule("USR-5", "Errors.Users.CannotDeactivateSelf");
        }

        if (MemberRules.OwnerOnly(membership, caller) is { } forbidden)
        {
            return forbidden;
        }

        if (membership.IsOwner
            && !await db.Set<ActivityMembership>().AnyAsync(m => m.IsOwner && m.Status == MembershipStatus.Active && m.Id != membership.Id, cancellationToken))
        {
            return Error.BusinessRule("USR-2", "Errors.Users.LastOwner");
        }

        var result = membership.Deactivate(clock.UtcNow.UtcDateTime, user.UserId);
        if (result.IsFailure)
        {
            return result;
        }

        audit.Record("Member.Deactivated", nameof(ActivityMembership), membership.Id.ToString());
        await db.SaveChangesAsync(cancellationToken);
        return result;
    }
}

[RequiresPermission(Permissions.Users.Manage)]
[RequiresModule(ModuleCodes.Users)]
public sealed class ReactivateMemberHandler(IAppDbContext db, IPermissionService permissions, ILimitGuard limits, IAuditWriter audit)
    : IHandler<ReactivateMemberCommand, Result>
{
    public async Task<Result> HandleAsync(ReactivateMemberCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var membership = await db.Set<ActivityMembership>().SingleOrDefaultAsync(m => m.Id == request.MembershipId, cancellationToken);
        var caller = await permissions.GetAccessAsync(cancellationToken);
        if (membership is null || caller is null)
        {
            return Error.NotFound("USR-1", "Errors.Users.NotFound");
        }

        if (MemberRules.OwnerOnly(membership, caller) is { } forbidden)
        {
            return forbidden;
        }

        if (membership.IsActive)
        {
            return Result.Success();
        }

        var room = await limits.EnsureCanAddAsync(LimitKeys.MaxUsers, 1, cancellationToken); // USR-6
        if (room.IsFailure)
        {
            return room;
        }

        membership.Reactivate();
        audit.Record("Member.Reactivated", nameof(ActivityMembership), membership.Id.ToString());
        await db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}
