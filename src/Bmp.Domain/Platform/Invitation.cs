using Bmp.Domain.Common;

namespace Bmp.Domain.Platform;

public enum InvitationStatus
{
    Pending,
    Accepted,
    Revoked,
    Expired,
}

/// <summary>
/// USR-4: an email invitation, single use, valid for <c>Invite.ExpiryDays</c>. Only the SHA-256 of the token is
/// stored; the token itself goes to the invitee once.
/// </summary>
public sealed class Invitation : TenantEntity, IAudited
{
    private readonly List<InvitationRole> _roles = [];

    private Invitation()
    {
        Email = string.Empty;
        TokenHash = [];
    }

    /// <summary>Normalized (trimmed, upper-case invariant).</summary>
    public string Email { get; private set; }

    [Sensitive]
    public byte[] TokenHash { get; private set; }

    public InvitationStatus Status { get; private set; }

    public DateTime ExpiresAtUtc { get; private set; }

    public BranchScope BranchScope { get; private set; }

    public Guid? AcceptedByUserId { get; private set; }

    public DateTime? AcceptedAtUtc { get; private set; }

    public IReadOnlyCollection<InvitationRole> Roles => _roles;

    public static string NormalizeEmail(string email) => email.Trim().ToUpperInvariant();

    public static Invitation Create(string email, byte[] tokenHash, DateTime expiresAtUtc, BranchScope branchScope, IReadOnlyCollection<Guid> roleIds)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(email);
        ArgumentNullException.ThrowIfNull(tokenHash);
        ArgumentNullException.ThrowIfNull(roleIds);
        if (tokenHash.Length != 32)
        {
            throw new DomainException("Token hash must be SHA-256.");
        }

        if (roleIds.Count == 0)
        {
            throw new DomainException("An invitation needs at least one role.");
        }

        var invitation = new Invitation
        {
            Email = NormalizeEmail(email),
            TokenHash = tokenHash,
            Status = InvitationStatus.Pending,
            ExpiresAtUtc = expiresAtUtc,
            BranchScope = branchScope,
        };

        foreach (var roleId in roleIds.Distinct())
        {
            invitation._roles.Add(new InvitationRole(invitation.Id, roleId));
        }

        return invitation;
    }

    public Result Accept(Guid userId, string userEmail, DateTime nowUtc)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userEmail);

        if (Status != InvitationStatus.Pending)
        {
            return Error.Conflict("USR-4", "Errors.Invitations.NotPending");
        }

        if (nowUtc >= ExpiresAtUtc)
        {
            Status = InvitationStatus.Expired;
            return Error.BusinessRule("USR-4", "Errors.Invitations.Expired");
        }

        if (NormalizeEmail(userEmail) != Email)
        {
            return Error.Forbidden("USR-4", "Errors.Invitations.OtherEmail");
        }

        Status = InvitationStatus.Accepted;
        AcceptedByUserId = userId;
        AcceptedAtUtc = nowUtc;
        return Result.Success();
    }

    public Result Revoke()
    {
        if (Status != InvitationStatus.Pending)
        {
            return Error.Conflict("USR-4", "Errors.Invitations.NotPending");
        }

        Status = InvitationStatus.Revoked;
        return Result.Success();
    }
}

public sealed class InvitationRole : TenantEntity
{
    private InvitationRole()
    {
    }

    internal InvitationRole(Guid invitationId, Guid roleId)
    {
        InvitationId = invitationId;
        RoleId = roleId;
    }

    public Guid InvitationId { get; private set; }

    public Guid RoleId { get; private set; }
}
