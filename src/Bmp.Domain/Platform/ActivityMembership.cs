using Bmp.Domain.Common;

namespace Bmp.Domain.Platform;

public enum MembershipStatus
{
    Active,
    Inactive,
}

/// <summary>BRN-3.</summary>
public enum BranchScope
{
    All,
    Assigned,
}

/// <summary>
/// A user's access to one Activity (ERD §3.5, USR-1). Every change that can alter effective permissions
/// increments <see cref="PermissionVersion"/>, which keys the permission cache (ROL-7, R5).
/// Rules that span members (USR-2: at least one active Owner) are enforced by the Application service.
/// </summary>
public sealed class ActivityMembership : TenantEntity, IHasRowVersion, IAudited
{
    private readonly List<ActivityMembershipRole> _roles = [];

    private ActivityMembership()
    {
    }

    public Guid UserId { get; private set; }

    public MembershipStatus Status { get; private set; }

    public bool IsOwner { get; private set; }

    public bool IsPrimaryOwner { get; private set; }

    public BranchScope BranchScope { get; private set; }

    /// <summary>BRN-9. FK to Branch arrives with the Branch table (Phase 3).</summary>
    public Guid? DefaultBranchId { get; private set; }

    public int PermissionVersion { get; private set; }

    public DateTime? DeactivatedAtUtc { get; private set; }

    public Guid? DeactivatedBy { get; private set; }

    /// <summary>Full assignment history (§13.3); active ones have no <c>RemovedAtUtc</c>.</summary>
    public IReadOnlyCollection<ActivityMembershipRole> Roles => _roles;

    public byte[] RowVersion { get; private set; } = [];

    public bool IsActive => Status == MembershipStatus.Active;

    public IEnumerable<Guid> ActiveRoleIds => _roles.Where(r => r.IsActive).Select(r => r.RoleId);

    /// <summary>ACT-1: the creator of an Activity.</summary>
    public static ActivityMembership PrimaryOwner(Guid userId) => Create(userId, isOwner: true, isPrimaryOwner: true, BranchScope.All);

    /// <summary>USR-4: an invited member. Owners always see all branches (BRN-3).</summary>
    public static ActivityMembership Member(Guid userId, BranchScope branchScope) =>
        Create(userId, isOwner: false, isPrimaryOwner: false, branchScope);

    public Result AssignRole(Guid roleId, DateTime nowUtc, Guid by)
    {
        if (_roles.Any(r => r.IsActive && r.RoleId == roleId))
        {
            return Error.Conflict("ROL-ASSIGNED", "Errors.Roles.AlreadyAssigned");
        }

        _roles.Add(new ActivityMembershipRole(Id, roleId, nowUtc, by));
        BumpPermissionVersion();
        return Result.Success();
    }

    public Result RemoveRole(Guid roleId, DateTime nowUtc, Guid by)
    {
        var assignment = _roles.FirstOrDefault(r => r.IsActive && r.RoleId == roleId);
        if (assignment is null)
        {
            return Error.NotFound("ROL-NOT-ASSIGNED", "Errors.Roles.NotAssigned");
        }

        assignment.Remove(nowUtc, by);
        BumpPermissionVersion();
        return Result.Success();
    }

    /// <summary>USR-5: access ends on the next request; history keeps the member's name.</summary>
    public Result Deactivate(DateTime nowUtc, Guid by)
    {
        if (IsPrimaryOwner)
        {
            return Error.BusinessRule("USR-2", "Errors.Users.PrimaryOwnerCannotBeDeactivated");
        }

        if (!IsActive)
        {
            return Result.Success();
        }

        Status = MembershipStatus.Inactive;
        DeactivatedAtUtc = nowUtc;
        DeactivatedBy = by;
        BumpPermissionVersion();
        return Result.Success();
    }

    public void Reactivate()
    {
        if (IsActive)
        {
            return;
        }

        Status = MembershipStatus.Active;
        DeactivatedAtUtc = null;
        DeactivatedBy = null;
        BumpPermissionVersion();
    }

    /// <summary>BRN-3: Owners always see every branch, so their scope cannot be narrowed.</summary>
    public Result ChangeBranchScope(BranchScope scope)
    {
        if (IsOwner && scope != BranchScope.All)
        {
            return Error.BusinessRule("BRN-3", "Errors.Branches.OwnersSeeAllBranches");
        }

        if (BranchScope != scope)
        {
            BranchScope = scope;
            BumpPermissionVersion();
        }

        return Result.Success();
    }

    /// <summary>BRN-9: a member with exactly one assigned branch has it as their default and cannot change it.</summary>
    public void SetDefaultBranch(Guid? branchId) => DefaultBranchId = branchId;

    /// <summary>Called when a role this member holds changes its permissions, or its module set changes (ROL-7).</summary>
    public void BumpPermissionVersion() => PermissionVersion++;

    private static ActivityMembership Create(Guid userId, bool isOwner, bool isPrimaryOwner, BranchScope branchScope)
    {
        if (userId == Guid.Empty)
        {
            throw new DomainException("A membership needs a user.");
        }

        return new ActivityMembership
        {
            UserId = userId,
            Status = MembershipStatus.Active,
            IsOwner = isOwner,
            IsPrimaryOwner = isPrimaryOwner,
            BranchScope = isOwner ? BranchScope.All : branchScope,
            PermissionVersion = 1,
        };
    }
}

/// <summary>ERD §3.5. Assignment history: never deleted (§13.3).</summary>
public sealed class ActivityMembershipRole : TenantEntity
{
    private ActivityMembershipRole()
    {
    }

    internal ActivityMembershipRole(Guid membershipId, Guid roleId, DateTime assignedAtUtc, Guid assignedBy)
    {
        MembershipId = membershipId;
        RoleId = roleId;
        AssignedAtUtc = assignedAtUtc;
        AssignedBy = assignedBy;
    }

    public Guid MembershipId { get; private set; }

    public Guid RoleId { get; private set; }

    public DateTime AssignedAtUtc { get; private set; }

    public Guid AssignedBy { get; private set; }

    public DateTime? RemovedAtUtc { get; private set; }

    public Guid? RemovedBy { get; private set; }

    public bool IsActive => RemovedAtUtc is null;

    internal void Remove(DateTime nowUtc, Guid by)
    {
        RemovedAtUtc = nowUtc;
        RemovedBy = by;
    }
}

/// <summary>ERD §3.5 (platform.ActivityMembershipBranch): which branches an <c>Assigned</c> member can reach (BRN-3).</summary>
public sealed class ActivityMembershipBranch : TenantEntity
{
    private ActivityMembershipBranch()
    {
    }

    public Guid MembershipId { get; private set; }

    public Guid BranchId { get; private set; }

    public static ActivityMembershipBranch Create(Guid membershipId, Guid branchId)
    {
        if (membershipId == Guid.Empty || branchId == Guid.Empty)
        {
            throw new DomainException("A branch assignment needs a membership and a branch.");
        }

        return new ActivityMembershipBranch { MembershipId = membershipId, BranchId = branchId };
    }
}
