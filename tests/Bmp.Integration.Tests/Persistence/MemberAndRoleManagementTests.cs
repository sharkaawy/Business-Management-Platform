using System.Security.Claims;
using Bmp.Application;
using Bmp.Application.Abstractions;
using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Activities;
using Bmp.Application.Authorization;
using Bmp.Application.Invitations;
using Bmp.Application.Querying;
using Bmp.Application.Roles;
using Bmp.Application.Users;
using Bmp.Domain.Common;
using Bmp.Domain.Platform;
using Bmp.Infrastructure;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Bmp.Integration.Tests.Persistence;

/// <summary>USR-2..6, ROL-1..8, BRN-3, P-2: members, invitations and roles through the real pipeline.</summary>
public sealed class MemberAndRoleManagementTests(DbFixture fixture) : IClassFixture<DbFixture>
{
    [Fact]
    public async Task An_invitation_is_accepted_into_a_member_with_the_invited_roles()
    {
        var (activity, owner) = await NewActivity();
        var sales = await RoleId(activity, SystemRoles.Sales);
        var invitee = await fixture.NewUser($"new-{Guid.NewGuid():N}@test.local");

        var link = (await Member<InviteMemberCommand, Result<InvitationLink>>(activity, owner, new InviteMemberCommand(invitee.Email, [sales], BranchScope.Assigned))).Value;
        var accepted = await AsUser<AcceptInvitationCommand, Result<AcceptedInvitation>>(invitee.Id, invitee.Email, new AcceptInvitationCommand(link.Token));

        accepted.IsSuccess.ShouldBeTrue();
        var members = (await Member<ListMembersQuery, Result<PagedResult<MemberView>>>(activity, owner, new ListMembersQuery())).Value;
        var joined = members.Items.Single(m => m.UserId == invitee.Id);
        joined.Roles.ShouldBe(["Sales"]);
        joined.BranchScope.ShouldBe(BranchScope.Assigned);
        joined.IsOwner.ShouldBeFalse();
        joined.Email.ShouldBe(invitee.Email);
        members.Items.First().IsPrimaryOwner.ShouldBeTrue();
        var invitations = (await Member<ListInvitationsQuery, Result<IReadOnlyList<InvitationView>>>(activity, owner, new ListInvitationsQuery())).Value;
        invitations.Single().Status.ShouldBe(InvitationStatus.Accepted);
    }

    [Fact]
    public async Task Invitations_are_validated()
    {
        var (activity, owner) = await NewActivity();
        var sales = await RoleId(activity, SystemRoles.Sales);
        var ownerRole = await RoleId(activity, SystemRoles.Owner);

        (await Invite(activity, owner, "not-an-email", sales)).Error!.Type.ShouldBe(ErrorType.Validation);
        (await Invite(activity, owner, "a@test.local")).Error!.Code.ShouldBe("ROL-1"); // no role
        (await Invite(activity, owner, "a@test.local", Guid.NewGuid())).Error!.Type.ShouldBe(ErrorType.NotFound);
        (await Invite(activity, owner, "a@test.local", ownerRole)).Error!.Code.ShouldBe("USR-3");

        (await Invite(activity, owner, "dup@test.local", sales)).IsSuccess.ShouldBeTrue();
        (await Invite(activity, owner, "DUP@test.local", sales)).Error!.Type.ShouldBe(ErrorType.Conflict);

        var existing = await AddMember(activity, SystemRoles.Cashier);
        (await Invite(activity, owner, existing.Email, sales)).Error!.Code.ShouldBe("USR-4");
    }

    [Fact]
    public async Task A_revoked_invitation_can_no_longer_be_accepted()
    {
        var (activity, owner) = await NewActivity();
        var invitee = await fixture.NewUser($"r-{Guid.NewGuid():N}@test.local");
        var link = (await Invite(activity, owner, invitee.Email, await RoleId(activity, SystemRoles.Sales))).Value;
        var id = (await Member<ListInvitationsQuery, Result<IReadOnlyList<InvitationView>>>(activity, owner, new ListInvitationsQuery())).Value.Single().Id;

        (await Member<RevokeInvitationCommand, Result>(activity, owner, new RevokeInvitationCommand(id))).IsSuccess.ShouldBeTrue();

        (await AsUser<AcceptInvitationCommand, Result<AcceptedInvitation>>(invitee.Id, invitee.Email, new AcceptInvitationCommand(link.Token)))
            .Error!.Type.ShouldBe(ErrorType.Conflict);
    }

    [Fact]
    public async Task Acceptance_is_blocked_when_the_plan_has_no_room_for_another_member()
    {
        var (activity, owner) = await NewActivity(); // trial: MAX_USERS = 3, the owner is one
        await AddMember(activity, SystemRoles.Cashier);
        await AddMember(activity, SystemRoles.Cashier);
        var invitee = await fixture.NewUser($"full-{Guid.NewGuid():N}@test.local");
        var link = (await Invite(activity, owner, invitee.Email, await RoleId(activity, SystemRoles.Sales))).Value;

        var result = await AsUser<AcceptInvitationCommand, Result<AcceptedInvitation>>(invitee.Id, invitee.Email, new AcceptInvitationCommand(link.Token));

        result.Error!.Code.ShouldBe("PLN-8");
    }

    [Fact]
    public async Task Changing_roles_takes_effect_on_the_members_next_request()
    {
        var (activity, owner) = await NewActivity();
        var member = await AddMember(activity, SystemRoles.Cashier);
        (await Has(activity, member.Id, Permissions.Invoices.Cancel)).ShouldBeFalse();

        var accountant = await RoleId(activity, SystemRoles.Accountant);
        (await Member<ChangeMemberRolesCommand, Result>(activity, owner, new ChangeMemberRolesCommand(member.MembershipId, [accountant]))).IsSuccess.ShouldBeTrue();

        (await Has(activity, member.Id, Permissions.Invoices.Cancel)).ShouldBeTrue();
        (await Has(activity, member.Id, Permissions.Invoices.Create)).ShouldBeFalse(); // the Cashier role was removed
    }

    [Fact]
    public async Task The_Owner_role_cannot_be_handed_out_or_taken_from_an_owner_and_only_owners_manage_owners()
    {
        var (activity, owner) = await NewActivity();
        var manager = await AddMember(activity, SystemRoles.Manager);
        var ownerMembership = (await Member<ListMembersQuery, Result<PagedResult<MemberView>>>(activity, owner, new ListMembersQuery())).Value.Items.First(m => m.IsPrimaryOwner);
        var ownerRole = await RoleId(activity, SystemRoles.Owner);
        var sales = await RoleId(activity, SystemRoles.Sales);

        (await Member<ChangeMemberRolesCommand, Result>(activity, owner, new ChangeMemberRolesCommand(manager.MembershipId, [ownerRole]))).Error!.Code.ShouldBe("USR-3");
        (await Member<ChangeMemberRolesCommand, Result>(activity, owner, new ChangeMemberRolesCommand(ownerMembership.MembershipId, [sales]))).Error!.Code.ShouldBe("USR-2");
        // a Manager holds Users.Manage but is not an Owner (P-2)
        (await Member<ChangeMemberRolesCommand, Result>(activity, manager.Id, new ChangeMemberRolesCommand(ownerMembership.MembershipId, [ownerRole, sales])))
            .Error!.Type.ShouldBe(ErrorType.Forbidden);
        (await Member<DeactivateMemberCommand, Result>(activity, manager.Id, new DeactivateMemberCommand(ownerMembership.MembershipId))).Error!.Type.ShouldBe(ErrorType.Forbidden);
    }

    [Fact]
    public async Task A_deactivated_member_loses_access_at_once_and_reactivation_respects_the_limit()
    {
        var (activity, owner) = await NewActivity();
        var member = await AddMember(activity, SystemRoles.Manager);
        (await Has(activity, member.Id, Permissions.Users.View)).ShouldBeTrue();

        (await Member<DeactivateMemberCommand, Result>(activity, owner, new DeactivateMemberCommand(member.MembershipId))).IsSuccess.ShouldBeTrue();
        (await Has(activity, member.Id, Permissions.Users.View)).ShouldBeFalse();

        await AddMember(activity, SystemRoles.Cashier);
        await AddMember(activity, SystemRoles.Cashier); // owner + 2 = 3 active: the trial limit
        (await Member<ReactivateMemberCommand, Result>(activity, owner, new ReactivateMemberCommand(member.MembershipId))).Error!.Code.ShouldBe("PLN-8");
    }

    [Fact]
    public async Task Nobody_deactivates_themselves_and_the_primary_owner_stays()
    {
        var (activity, owner) = await NewActivity();
        var manager = await AddMember(activity, SystemRoles.Manager);
        var ownerMember = (await Member<ListMembersQuery, Result<PagedResult<MemberView>>>(activity, owner, new ListMembersQuery())).Value.Items.First(m => m.IsPrimaryOwner);

        (await Member<DeactivateMemberCommand, Result>(activity, manager.Id, new DeactivateMemberCommand(manager.MembershipId))).Error!.Code.ShouldBe("USR-5");
        (await Member<DeactivateMemberCommand, Result>(activity, owner, new DeactivateMemberCommand(ownerMember.MembershipId))).Error!.Code.ShouldBe("USR-5"); // self
    }

    [Fact]
    public async Task Branch_scope_can_be_set_for_members_but_not_narrowed_for_owners()
    {
        var (activity, owner) = await NewActivity();
        var cashier = await AddMember(activity, SystemRoles.Cashier);
        var ownerMember = (await Member<ListMembersQuery, Result<PagedResult<MemberView>>>(activity, owner, new ListMembersQuery())).Value.Items.First(m => m.IsPrimaryOwner);

        (await Member<SetMemberBranchScopeCommand, Result>(activity, owner, new SetMemberBranchScopeCommand(cashier.MembershipId, BranchScope.All))).IsSuccess.ShouldBeTrue();
        (await Member<SetMemberBranchScopeCommand, Result>(activity, owner, new SetMemberBranchScopeCommand(ownerMember.MembershipId, BranchScope.Assigned))).Error!.Code.ShouldBe("BRN-3");

        var listed = (await Member<ListMembersQuery, Result<PagedResult<MemberView>>>(activity, owner, new ListMembersQuery())).Value.Items.Single(m => m.MembershipId == cashier.MembershipId);
        listed.BranchScope.ShouldBe(BranchScope.All);
    }

    [Fact]
    public async Task Only_holders_of_Users_Manage_may_invite()
    {
        var (activity, _) = await NewActivity();
        var cashier = await AddMember(activity, SystemRoles.Cashier);
        var sales = await RoleId(activity, SystemRoles.Sales);

        (await Invite(activity, cashier.Id, "x@test.local", sales)).Error!.Code.ShouldBe("ROL-6");
    }

    [Fact]
    public async Task A_custom_role_is_created_updated_and_its_holders_see_the_change()
    {
        var (activity, owner) = await NewActivity();
        var member = await AddMember(activity, SystemRoles.Cashier);
        var created = await Member<CreateRoleCommand, Result<Guid>>(activity, owner,
            new CreateRoleCommand("SUPERVISOR", "Supervisor", null, 15m, [Permissions.Invoices.View, Permissions.Reports.Sales]));
        created.IsSuccess.ShouldBeTrue();
        await Member<ChangeMemberRolesCommand, Result>(activity, owner, new ChangeMemberRolesCommand(member.MembershipId, [created.Value]));
        (await Has(activity, member.Id, Permissions.Reports.Sales)).ShouldBeTrue();

        var updated = await Member<UpdateRoleCommand, Result>(activity, owner,
            new UpdateRoleCommand(created.Value, "Supervisor", "مشرف", 15m, [Permissions.Invoices.View]));

        updated.IsSuccess.ShouldBeTrue();
        (await Has(activity, member.Id, Permissions.Reports.Sales)).ShouldBeFalse(); // ROL-7: the next request, not the cache expiry
        (await Has(activity, member.Id, Permissions.Invoices.View)).ShouldBeTrue();
        var detail = (await Member<GetRoleQuery, Result<RoleDetail>>(activity, owner, new GetRoleQuery(created.Value))).Value;
        detail.Permissions.ShouldBe([Permissions.Invoices.View]);
        detail.Role.NameAr.ShouldBe("مشرف");
        detail.Role.ActiveMembers.ShouldBe(1);
    }

    [Fact]
    public async Task Role_input_is_validated()
    {
        var (activity, owner) = await NewActivity();

        (await CreateRole(activity, owner, "X", "Bad code")).Error!.Type.ShouldBe(ErrorType.Validation);
        (await CreateRole(activity, owner, "GOOD", "Good", ["Nope.Nothing"])).Error!.Code.ShouldBe("ROL-3");
        (await CreateRole(activity, owner, "GOOD", "Good", [], discount: 150m)).Error!.Code.ShouldBe("INV-8");
        (await CreateRole(activity, owner, "GOOD", "Good")).IsSuccess.ShouldBeTrue();
        (await CreateRole(activity, owner, "GOOD", "Again")).Error!.Type.ShouldBe(ErrorType.Conflict);
        (await CreateRole(activity, owner, "Manager", "Clash")).Error!.Type.ShouldBe(ErrorType.Conflict); // system role codes count too
    }

    [Fact]
    public async Task The_Owner_role_is_locked_and_deactivating_a_role_removes_it_from_its_holders_effective_set()
    {
        var (activity, owner) = await NewActivity();
        var ownerRole = await RoleId(activity, SystemRoles.Owner);
        var member = await AddMember(activity, SystemRoles.Manager);
        var manager = await RoleId(activity, SystemRoles.Manager);

        (await Member<UpdateRoleCommand, Result>(activity, owner, new UpdateRoleCommand(ownerRole, "Owner", null, null, [Permissions.Users.View]))).Error!.Code.ShouldBe("ROL-2");
        (await Member<DeactivateRoleCommand, Result>(activity, owner, new DeactivateRoleCommand(ownerRole))).Error!.Code.ShouldBe("ROL-2");

        (await Member<DeactivateRoleCommand, Result>(activity, owner, new DeactivateRoleCommand(manager))).IsSuccess.ShouldBeTrue();
        (await Has(activity, member.Id, Permissions.Users.View)).ShouldBeFalse();

        (await Member<ActivateRoleCommand, Result>(activity, owner, new ActivateRoleCommand(manager))).IsSuccess.ShouldBeTrue();
        (await Has(activity, member.Id, Permissions.Users.View)).ShouldBeTrue();
    }

    [Fact]
    public async Task Roles_list_counts_permissions_and_active_holders()
    {
        var (activity, owner) = await NewActivity();
        await AddMember(activity, SystemRoles.Cashier);

        var roles = (await Member<Bmp.Application.Roles.ListRolesQuery, Result<IReadOnlyList<Bmp.Application.Roles.RoleView>>>(activity, owner, new Bmp.Application.Roles.ListRolesQuery())).Value;

        roles.Count(r => r.IsSystemRole).ShouldBe(6);
        roles.Single(r => r.SystemRoleKey == SystemRoles.Cashier).ActiveMembers.ShouldBe(1);
        roles.Single(r => r.SystemRoleKey == SystemRoles.Owner).PermissionCount.ShouldBe(Permissions.All.Count);
    }

    [Fact]
    public async Task Member_and_role_changes_write_audit_entries()
    {
        var (activity, owner) = await NewActivity();
        await CreateRole(activity, owner, "AUDITED", "Audited");
        await Invite(activity, owner, $"audit-{Guid.NewGuid():N}@test.local", await RoleId(activity, SystemRoles.Sales));

        await using var db = fixture.Create(null).Db;
        var actions = await db.AuditLogs.Where(a => a.ActivityId == activity).Select(a => a.Action).ToListAsync();
        actions.ShouldContain("Role.Created");
        actions.ShouldContain("Invitation.Created");
    }

    private Task<Result<InvitationLink>> Invite(Guid activity, Guid user, string email, params Guid[] roles) =>
        Member<InviteMemberCommand, Result<InvitationLink>>(activity, user, new InviteMemberCommand(email, roles, BranchScope.All));

    private Task<Result<Guid>> CreateRole(Guid activity, Guid user, string code, string name, string[]? permissions = null, decimal? discount = null) =>
        Member<CreateRoleCommand, Result<Guid>>(activity, user, new CreateRoleCommand(code, name, null, discount, permissions ?? []));

    /// <summary>A registered, approved Activity with its Primary Owner (the Owner role holds every permission).</summary>
    private async Task<(Guid Activity, Guid Owner)> NewActivity()
    {
        var owner = await fixture.NewUser();
        var registered = await AsUser<RegisterActivityCommand, Result<Guid>>(owner, null,
            new RegisterActivityCommand("Mgmt Shop", null, $"REG-{Guid.NewGuid():N}", null, "OM"));
        var activity = registered.Value;
        (await Platform<ApproveActivityCommand, Result>(new ApproveActivityCommand(activity))).IsSuccess.ShouldBeTrue();
        return (activity, owner);
    }

    private async Task<(Guid Id, string Email, Guid MembershipId)> AddMember(Guid activity, string systemRole)
    {
        var user = await fixture.NewUser($"m-{Guid.NewGuid():N}@test.local");
        await using var db = fixture.Create(activity).Db;
        var role = await db.Set<Role>().SingleAsync(r => r.SystemRoleKey == systemRole);
        var membership = ActivityMembership.Member(user.Id, BranchScope.All);
        db.Add(membership);
        membership.AssignRole(role.Id, fixture.Clock.UtcNow.UtcDateTime, fixture.User.UserId);
        await db.SaveChangesAsync();
        return (user.Id, user.Email, membership.Id);
    }

    private async Task<Guid> RoleId(Guid activity, string systemRole)
    {
        await using var db = fixture.Create(activity).Db;
        return await db.Set<Role>().Where(r => r.SystemRoleKey == systemRole).Select(r => r.Id).SingleAsync();
    }

    private async Task<bool> Has(Guid activity, Guid user, string permission)
    {
        using var provider = Provider();
        using var scope = provider.CreateScope();
        Sign(scope, user, null, activity, platformAdmin: false);
        var access = await scope.ServiceProvider.GetRequiredService<IPermissionService>().GetAccessAsync();
        return access?.Has(permission) == true;
    }

    private Task<TResult> Member<TRequest, TResult>(Guid activity, Guid user, TRequest request) => Run<TRequest, TResult>(user, null, activity, false, request);

    private Task<TResult> AsUser<TRequest, TResult>(Guid user, string? email, TRequest request) => Run<TRequest, TResult>(user, email, null, false, request);

    private Task<TResult> Platform<TRequest, TResult>(TRequest request) => Run<TRequest, TResult>(Guid.NewGuid(), null, null, true, request);

    private async Task<TResult> Run<TRequest, TResult>(Guid user, string? email, Guid? activity, bool platformAdmin, TRequest request)
    {
        using var provider = Provider();
        using var scope = provider.CreateScope();
        Sign(scope, user, email, activity, platformAdmin);
        return await scope.ServiceProvider.GetRequiredService<IHandler<TRequest, TResult>>().HandleAsync(request);
    }

    private ServiceProvider Provider()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:DefaultConnection"] = fixture.ConnectionString })
            .Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddApplication().AddInfrastructure(configuration);
        return services.BuildServiceProvider();
    }

    private static void Sign(IServiceScope scope, Guid user, string? email, Guid? activity, bool platformAdmin)
    {
        var claims = new List<Claim> { new(ClaimTypes.NameIdentifier, user.ToString()), new(BmpClaims.EmailVerified, "true") };
        if (email is not null)
        {
            claims.Add(new Claim(ClaimTypes.Email, email));
        }

        if (activity is not null)
        {
            claims.Add(new Claim(BmpClaims.ActivityId, activity.ToString()!));
        }

        if (platformAdmin)
        {
            claims.Add(new Claim(ClaimTypes.Role, "PlatformAdmin"));
        }

        scope.ServiceProvider.GetRequiredService<IHttpContextAccessor>().HttpContext =
            new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(claims, "test")) };
    }
}
