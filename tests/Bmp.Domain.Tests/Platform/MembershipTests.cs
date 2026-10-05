using Bmp.Domain.Common;
using Bmp.Domain.Platform;

namespace Bmp.Domain.Tests.Platform;

/// <summary>USR-1, USR-2, USR-5, ROL-7, BRN-3.</summary>
public sealed class MembershipTests
{
    private static readonly DateTime Now = new(2026, 10, 4, 10, 0, 0, DateTimeKind.Utc);
    private static readonly Guid Admin = Guid.NewGuid();

    [Fact]
    public void Primary_owner_is_an_owner_with_all_branches()
    {
        var m = ActivityMembership.PrimaryOwner(Guid.NewGuid());

        m.IsOwner.ShouldBeTrue();
        m.IsPrimaryOwner.ShouldBeTrue();
        m.BranchScope.ShouldBe(BranchScope.All);
        m.IsActive.ShouldBeTrue();
    }

    [Fact]
    public void Member_keeps_the_requested_branch_scope()
    {
        ActivityMembership.Member(Guid.NewGuid(), BranchScope.Assigned).BranchScope.ShouldBe(BranchScope.Assigned);
    }

    [Fact]
    public void Every_permission_affecting_change_bumps_the_version()
    {
        // ROL-7: the cache is keyed by this number, so it must move on every change.
        var role = Guid.NewGuid();
        var m = ActivityMembership.Member(Guid.NewGuid(), BranchScope.All);
        var v = m.PermissionVersion;

        m.AssignRole(role, Now, Admin).IsSuccess.ShouldBeTrue();
        m.PermissionVersion.ShouldBe(++v);

        m.RemoveRole(role, Now, Admin).IsSuccess.ShouldBeTrue();
        m.PermissionVersion.ShouldBe(++v);

        m.Deactivate(Now, Admin).IsSuccess.ShouldBeTrue();
        m.PermissionVersion.ShouldBe(++v);

        m.Reactivate();
        m.PermissionVersion.ShouldBe(++v);

        m.BumpPermissionVersion();
        m.PermissionVersion.ShouldBe(++v);
    }

    [Fact]
    public void Assigning_the_same_role_twice_is_a_conflict_and_keeps_the_version()
    {
        var role = Guid.NewGuid();
        var m = ActivityMembership.Member(Guid.NewGuid(), BranchScope.All);
        m.AssignRole(role, Now, Admin);
        var v = m.PermissionVersion;

        var result = m.AssignRole(role, Now, Admin);

        result.Error!.Type.ShouldBe(ErrorType.Conflict);
        m.PermissionVersion.ShouldBe(v);
    }

    [Fact]
    public void Removed_roles_stay_in_history_and_can_be_assigned_again()
    {
        var role = Guid.NewGuid();
        var m = ActivityMembership.Member(Guid.NewGuid(), BranchScope.All);
        m.AssignRole(role, Now, Admin);
        m.RemoveRole(role, Now.AddHours(1), Admin);
        m.AssignRole(role, Now.AddHours(2), Admin).IsSuccess.ShouldBeTrue();

        m.Roles.Count.ShouldBe(2);
        m.ActiveRoleIds.ShouldBe([role]);
        m.Roles.First().RemovedAtUtc.ShouldBe(Now.AddHours(1));
    }

    [Fact]
    public void Removing_a_role_that_is_not_held_fails()
    {
        ActivityMembership.Member(Guid.NewGuid(), BranchScope.All)
            .RemoveRole(Guid.NewGuid(), Now, Admin).Error!.Type.ShouldBe(ErrorType.NotFound);
    }

    [Fact]
    public void Primary_owner_cannot_be_deactivated()
    {
        var result = ActivityMembership.PrimaryOwner(Guid.NewGuid()).Deactivate(Now, Admin);

        result.Error!.Code.ShouldBe("USR-2");
    }

    [Fact]
    public void Deactivation_records_who_and_when()
    {
        var m = ActivityMembership.Member(Guid.NewGuid(), BranchScope.All);
        m.Deactivate(Now, Admin);

        m.IsActive.ShouldBeFalse();
        m.DeactivatedAtUtc.ShouldBe(Now);
        m.DeactivatedBy.ShouldBe(Admin);
    }
}
