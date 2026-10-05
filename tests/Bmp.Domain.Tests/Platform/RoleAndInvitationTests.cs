using Bmp.Domain.Common;
using Bmp.Domain.Platform;

namespace Bmp.Domain.Tests.Platform;

/// <summary>ROL-1, ROL-8, INV-8, USR-4.</summary>
public sealed class RoleAndInvitationTests
{
    private static readonly DateTime Now = new(2026, 10, 4, 10, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Grant_and_revoke_report_whether_the_set_changed()
    {
        var role = Role.CreateCustom("SUPPORT", "Support", "الدعم", 5m);

        role.Grant("Invoices.View").ShouldBeTrue();
        role.Grant("Invoices.View").ShouldBeFalse();
        role.Grants("Invoices.View").ShouldBeTrue();
        role.Revoke("Invoices.View").ShouldBeTrue();
        role.Revoke("Invoices.View").ShouldBeFalse();
    }

    [Fact]
    public void System_roles_are_marked_with_their_template_key()
    {
        var role = Role.CreateSystem("Cashier", "Cashier", "أمين الصندوق", 5m);

        role.IsSystemRole.ShouldBeTrue();
        role.SystemRoleKey.ShouldBe("Cashier");
        role.Status.ShouldBe(RoleStatus.Active);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(101)]
    public void Discount_limit_must_be_a_percentage(int value)
    {
        Should.Throw<DomainException>(() => Role.CreateCustom("X", "X", null, value));
    }

    [Fact]
    public void Roles_are_deactivated_not_deleted()
    {
        var role = Role.CreateCustom("X", "X", null, null);
        role.Deactivate();

        role.Status.ShouldBe(RoleStatus.Inactive);
    }

    [Fact]
    public void Invitation_normalizes_email_and_needs_a_role()
    {
        var invitation = NewInvitation(" Sara@Example.com ");

        invitation.Email.ShouldBe("SARA@EXAMPLE.COM");
        invitation.Status.ShouldBe(InvitationStatus.Pending);
        Should.Throw<DomainException>(() => Invitation.Create("a@b.c", new byte[32], Now, BranchScope.All, []));
    }

    [Fact]
    public void Invitation_is_single_use()
    {
        var invitation = NewInvitation("sara@example.com");

        invitation.Accept(Guid.NewGuid(), "SARA@example.com", Now).IsSuccess.ShouldBeTrue();
        invitation.Status.ShouldBe(InvitationStatus.Accepted);
        invitation.Accept(Guid.NewGuid(), "sara@example.com", Now).Error!.Type.ShouldBe(ErrorType.Conflict);
    }

    [Fact]
    public void Expired_invitation_cannot_be_accepted_and_is_marked_expired()
    {
        var invitation = NewInvitation("sara@example.com");

        var result = invitation.Accept(Guid.NewGuid(), "sara@example.com", Now.AddDays(8));

        result.Error!.Code.ShouldBe("USR-4");
        invitation.Status.ShouldBe(InvitationStatus.Expired);
    }

    [Fact]
    public void Invitation_can_only_be_accepted_by_the_invited_email()
    {
        var invitation = NewInvitation("sara@example.com");

        invitation.Accept(Guid.NewGuid(), "other@example.com", Now).Error!.Type.ShouldBe(ErrorType.Forbidden);
        invitation.Status.ShouldBe(InvitationStatus.Pending);
    }

    [Fact]
    public void Revoked_invitation_cannot_be_accepted()
    {
        var invitation = NewInvitation("sara@example.com");
        invitation.Revoke().IsSuccess.ShouldBeTrue();

        invitation.Accept(Guid.NewGuid(), "sara@example.com", Now).IsFailure.ShouldBeTrue();
    }

    private static Invitation NewInvitation(string email) =>
        Invitation.Create(email, new byte[32], Now.AddDays(7), BranchScope.Assigned, [Guid.NewGuid()]);
}
