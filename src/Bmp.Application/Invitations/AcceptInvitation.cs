using Bmp.Application.Abstractions;
using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Authorization;
using Bmp.Application.Limits;
using Bmp.Domain.Common;
using Bmp.Domain.Platform;
using Microsoft.EntityFrameworkCore;

namespace Bmp.Application.Invitations;

/// <summary>USR-4: a signed-in user joins an Activity with the roles on the invitation.</summary>
public sealed record AcceptInvitationCommand(string Token) : ICommand<Result<AcceptedInvitation>>;

public sealed record AcceptedInvitation(Guid ActivityId, Guid MembershipId);

[AuthenticatedUser]
public sealed class AcceptInvitationHandler(
    IAppDbContext db,
    ITenantContext tenant,
    ITenantScope scope,
    ICurrentUser user,
    IClock clock,
    ILimitGuard limits)
    : IHandler<AcceptInvitationCommand, Result<AcceptedInvitation>>
{
    public async Task<Result<AcceptedInvitation>> HandleAsync(AcceptInvitationCommand command, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        // Every failure to find the invitation looks the same: a caller learns nothing about other Activities (ISO-3).
        var notFound = Error.NotFound("USR-4", "Errors.Invitations.NotFound");

        if (tenant.HasTenant)
        {
            return Error.BusinessRule("USR-4", "Errors.Invitations.AlreadyInActivityContext");
        }

        if (!user.IsEmailVerified)
        {
            // Without this, anyone could register with someone else's address and accept their invitation.
            return Error.Forbidden("USR-4", "Errors.Invitations.EmailNotVerified");
        }

        if (!InvitationTokens.TryParse(command.Token, out var activityId) || string.IsNullOrWhiteSpace(user.Email))
        {
            return notFound;
        }

        using var _ = scope.Begin(activityId);

        var hash = InvitationTokens.Hash(command.Token);
        var invitation = await db.Set<Invitation>()
            .Include(i => i.Roles)
            .SingleOrDefaultAsync(i => i.TokenHash == hash, cancellationToken);
        if (invitation is null)
        {
            return notFound;
        }

        var now = clock.UtcNow.UtcDateTime;
        var accepted = invitation.Accept(user.UserId, user.Email, now);
        if (accepted.IsFailure)
        {
            return accepted.Error;
        }

        var roleIds = invitation.Roles.Select(r => r.RoleId).ToList();
        var activeRoles = await db.Set<Role>()
            .CountAsync(r => roleIds.Contains(r.Id) && r.Status == RoleStatus.Active, cancellationToken);
        if (activeRoles != roleIds.Count)
        {
            return Error.BusinessRule("ROL-8", "Errors.Invitations.RoleUnavailable");
        }

        var existing = await db.Set<ActivityMembership>()
            .Include(m => m.Roles)
            .SingleOrDefaultAsync(m => m.UserId == user.UserId, cancellationToken);
        if (existing is { IsActive: true })
        {
            return Error.Conflict("USR-4", "Errors.Invitations.AlreadyMember");
        }

        var room = await limits.EnsureCanAddAsync(Authorization.LimitKeys.MaxUsers, 1, cancellationToken); // USR-6: acceptance is blocked when full
        if (room.IsFailure)
        {
            return room.Error;
        }

        var membership = existing;
        if (membership is null)
        {
            membership = ActivityMembership.Member(user.UserId, invitation.BranchScope);
            db.Set<ActivityMembership>().Add(membership);
        }
        else
        {
            membership.Reactivate();
        }

        foreach (var roleId in roleIds)
        {
            var assigned = membership.AssignRole(roleId, now, user.UserId);
            if (assigned.IsFailure && assigned.Error.Type != ErrorType.Conflict)
            {
                return assigned.Error;
            }
        }

        await db.SaveChangesAsync(cancellationToken);
        return new AcceptedInvitation(activityId, membership.Id);
    }
}
