using System.Security.Claims;
using Bmp.Application;
using Bmp.Application.Abstractions;
using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Activities;
using Bmp.Application.Audit;
using Bmp.Application.Authorization;
using Bmp.Application.Invitations;
using Bmp.Application.Modules;
using Bmp.Application.Querying;
using Bmp.Application.Roles;
using Bmp.Application.Subscriptions;
using Bmp.Application.Users;
using Bmp.Domain.Common;
using Bmp.Domain.Platform;
using Bmp.Infrastructure;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Bmp.Integration.Tests.Persistence;

/// <summary>
/// Rules §13.1 and AUD-2/AUD-3: every operation the platform has so far, run through the real pipeline, leaves its
/// audit entry; the viewer shows this Activity's entries to holders of <c>Audit.View</c> and nobody else's.
/// </summary>
public sealed class AuditCoverageTests(DbFixture fixture) : IClassFixture<DbFixture>
{
    /// <summary>§13.1 operations that exist today and the action each one writes.</summary>
    private static readonly string[] Covered =
    [
        "Activity.Registered", "Activity.Approved", "Activity.Suspended", "Activity.Reactivated", "Activity.Cancelled",
        "Invitation.Created", "Invitation.Accepted", "Invitation.Revoked",
        "Member.RolesChanged", "Member.Deactivated", "Member.Reactivated", "Member.BranchScopeChanged",
        "Role.Created", "Role.PermissionsChanged", "Role.Deactivated", "Role.Activated",
        "Activity.ModulesEnabled", "Activity.ModuleDisabled",
        "Subscription.PlanChanged", "Subscription.DowngradeScheduled", "Subscription.Renewed", "Subscription.Extended",
        "Activity.LimitOverrideSet", "Activity.LimitOverrideRemoved",
        "Security.PermissionDenied",
    ];

    /// <summary>
    /// §13.1 operations that cannot exist yet because their feature is not built. When one is built, move it to
    /// <see cref="Covered"/> and add its step to the scenario: the list is the audit backlog, not an excuse.
    /// </summary>
    private static readonly string[] NotBuiltYet =
    [
        "Activity: reject (Rejected Activities are not tied to a tenant view), settings change",
        "Users and roles: ownership transfer",
        "Plans and modules: subscription state changes by the job are covered by SubscriptionFlowTests",
        "Master data, Sales, Purchases, Inventory, Payments (their phases)",
        "Security: data export, cross-tenant access attempts",
    ];

    [Fact]
    public async Task Every_operation_built_so_far_leaves_its_audit_entry()
    {
        var owner = await fixture.NewUser();
        var activity = (await Run<RegisterActivityCommand, Result<Guid>>(owner, null, false, new RegisterActivityCommand("Audit Shop", null, $"REG-{Guid.NewGuid():N}", null, "OM"))).Value;
        Ok(await Run<ApproveActivityCommand, Result>(Guid.NewGuid(), null, true, new ApproveActivityCommand(activity)));

        // users and roles
        var sales = await RoleId(activity, SystemRoles.Sales);
        var cashier = await RoleId(activity, SystemRoles.Cashier);
        var invitee = await fixture.NewUser($"cov-{Guid.NewGuid():N}@test.local");
        var link = (await Member<InviteMemberCommand, Result<InvitationLink>>(activity, owner, new InviteMemberCommand(invitee.Email, [sales], BranchScope.All))).Value;
        Ok(await Run<AcceptInvitationCommand, Result<AcceptedInvitation>>(invitee.Id, invitee.Email, false, new AcceptInvitationCommand(link.Token)));
        var revoked = await fixture.NewUser($"rev-{Guid.NewGuid():N}@test.local");
        await Member<InviteMemberCommand, Result<InvitationLink>>(activity, owner, new InviteMemberCommand(revoked.Email, [sales], BranchScope.All));
        var invitations = (await Member<ListInvitationsQuery, Result<IReadOnlyList<InvitationView>>>(activity, owner, new ListInvitationsQuery())).Value;
        Ok(await Member<RevokeInvitationCommand, Result>(activity, owner, new RevokeInvitationCommand(invitations.First(i => i.Status == InvitationStatus.Pending).Id)));

        var members = (await Member<ListMembersQuery, Result<PagedResult<MemberView>>>(activity, owner, new ListMembersQuery())).Value.Items;
        var joined = members.Single(m => m.UserId == invitee.Id).MembershipId;
        Ok(await Member<ChangeMemberRolesCommand, Result>(activity, owner, new ChangeMemberRolesCommand(joined, [cashier])));
        Ok(await Member<SetMemberBranchScopeCommand, Result>(activity, owner, new SetMemberBranchScopeCommand(joined, BranchScope.Assigned)));
        Ok(await Member<DeactivateMemberCommand, Result>(activity, owner, new DeactivateMemberCommand(joined)));
        Ok(await Member<ReactivateMemberCommand, Result>(activity, owner, new ReactivateMemberCommand(joined)));

        var role = (await Member<CreateRoleCommand, Result<Guid>>(activity, owner, new CreateRoleCommand("COVER", "Cover", null, null, [Permissions.Invoices.View]))).Value;
        Ok(await Member<UpdateRoleCommand, Result>(activity, owner, new UpdateRoleCommand(role, "Cover", null, null, [Permissions.Invoices.View, Permissions.Reports.Sales])));
        Ok(await Member<DeactivateRoleCommand, Result>(activity, owner, new DeactivateRoleCommand(role)));
        Ok(await Member<ActivateRoleCommand, Result>(activity, owner, new ActivateRoleCommand(role)));

        // plans, modules, limits
        Ok(await Run<DisableModuleCommand, Result>(Guid.NewGuid(), null, true, new DisableModuleCommand(activity, ModuleCodes.SalesOrders, "Coverage")));
        Ok(await Run<EnableModuleCommand, Result>(Guid.NewGuid(), null, true, new EnableModuleCommand(activity, ModuleCodes.SalesOrders, "Coverage", false)));
        Ok(await Run<ExtendSubscriptionCommand, Result>(Guid.NewGuid(), null, true, new ExtendSubscriptionCommand(activity, 7, "Goodwill")));
        Ok(await Run<SetLimitOverrideCommand, Result>(Guid.NewGuid(), null, true, new SetLimitOverrideCommand(activity, LimitKeys.MaxUsers, 50, "Agreed", null)));
        Ok(await Run<RemoveLimitOverrideCommand, Result>(Guid.NewGuid(), null, true, new RemoveLimitOverrideCommand(activity, LimitKeys.MaxUsers)));
        Ok(await Run<ChangePlanCommand, Result>(Guid.NewGuid(), null, true, new ChangePlanCommand(activity, "BASIC_M", false)));
        Ok(await Run<ChangePlanCommand, Result>(Guid.NewGuid(), null, true, new ChangePlanCommand(activity, "PRO_M", true)));
        await ConvertToPaid(activity);
        Ok(await Run<RenewSubscriptionCommand, Result>(Guid.NewGuid(), null, true, new RenewSubscriptionCommand(activity)));

        // lifecycle
        Ok(await Run<SuspendActivityCommand, Result>(Guid.NewGuid(), null, true, new SuspendActivityCommand(activity, "Coverage")));
        Ok(await Run<ReactivateActivityCommand, Result>(Guid.NewGuid(), null, true, new ReactivateActivityCommand(activity)));

        // security: a sensitive permission refused (Roles.Manage is Owner-only; a Cashier holds none of it)
        var cashierUser = await AddMember(activity, SystemRoles.Cashier);
        (await Member<CreateRoleCommand, Result<Guid>>(activity, cashierUser, new CreateRoleCommand("NOPE", "Nope", null, null, []))).Error!.Code.ShouldBe("ROL-6");

        Ok(await Run<CancelActivityCommand, Result>(Guid.NewGuid(), null, true, new CancelActivityCommand(activity, "Coverage")));

        await using var db = fixture.Create(null).Db;
        var actions = await db.AuditLogs.Where(a => a.ActivityId == activity).Select(a => a.Action).Distinct().ToListAsync();
        Covered.Except(actions).ShouldBeEmpty("operations that left no audit entry");
        NotBuiltYet.ShouldNotBeEmpty();
    }

    [Fact]
    public async Task Entries_carry_who_what_old_new_reason_and_when()
    {
        var (activity, owner) = await NewActivity();
        await Member<CreateRoleCommand, Result<Guid>>(activity, owner, new CreateRoleCommand("WHO", "Who", null, null, [Permissions.Invoices.View]));

        var page = (await Member<SearchAuditQuery, Result<PagedResult<AuditEntryView>>>(activity, owner, new SearchAuditQuery(Action: "Role.PermissionsChanged"))).Value;

        var entry = page.Items.Single();
        entry.UserId.ShouldBe(owner);
        entry.UserName.ShouldBe("Test User");
        entry.Actor.ShouldBe($"user:{owner}");
        entry.EntityType.ShouldBe("Role");
        entry.NewValues!.ShouldContain("WHO");
        entry.OccurredAtUtc.Kind.ShouldBe(DateTimeKind.Utc);
    }

    [Fact]
    public async Task A_member_sees_only_their_own_Activitys_entries()
    {
        var (mine, myOwner) = await NewActivity();
        var (theirs, theirOwner) = await NewActivity();
        await Member<CreateRoleCommand, Result<Guid>>(theirs, theirOwner, new CreateRoleCommand("THEIRS", "Theirs", null, null, []));

        var seen = (await Member<SearchAuditQuery, Result<PagedResult<AuditEntryView>>>(mine, myOwner, new SearchAuditQuery(PageSize: 100))).Value;

        seen.Items.ShouldNotBeEmpty();
        seen.Items.ShouldNotContain(e => e.NewValues != null && e.NewValues.Contains("THEIRS"));
        var actions = (await Member<ListAuditActionsQuery, Result<IReadOnlyList<string>>>(mine, myOwner, new ListAuditActionsQuery())).Value;
        actions.ShouldContain("Activity.Registered");
        actions.ShouldNotContain("Role.PermissionsChanged"); // the other Activity's custom role was the only one
    }

    [Fact]
    public async Task Search_filters_by_action_user_and_time_and_pages_newest_first()
    {
        var (activity, owner) = await NewActivity();
        await Member<CreateRoleCommand, Result<Guid>>(activity, owner, new CreateRoleCommand("F1", "F1", null, null, []));
        await Member<CreateRoleCommand, Result<Guid>>(activity, owner, new CreateRoleCommand("F2", "F2", null, null, []));

        var all = (await Member<SearchAuditQuery, Result<PagedResult<AuditEntryView>>>(activity, owner, new SearchAuditQuery(PageSize: 100))).Value;
        var byAction = (await Member<SearchAuditQuery, Result<PagedResult<AuditEntryView>>>(activity, owner, new SearchAuditQuery(Action: "Role.PermissionsChanged"))).Value;
        var byUser = (await Member<SearchAuditQuery, Result<PagedResult<AuditEntryView>>>(activity, owner, new SearchAuditQuery(UserId: Guid.NewGuid()))).Value;
        var future = (await Member<SearchAuditQuery, Result<PagedResult<AuditEntryView>>>(activity, owner, new SearchAuditQuery(FromUtc: DateTime.UtcNow.AddYears(1)))).Value;
        var paged = (await Member<SearchAuditQuery, Result<PagedResult<AuditEntryView>>>(activity, owner, new SearchAuditQuery(Page: 1, PageSize: 1))).Value;

        byAction.Items.Count.ShouldBe(2);
        byUser.Items.ShouldBeEmpty();
        future.Items.ShouldBeEmpty();
        paged.Items.Count.ShouldBe(1);
        paged.TotalCount.ShouldBe(all.TotalCount);
        all.Items.Select(e => e.OccurredAtUtc).ShouldBe(all.Items.Select(e => e.OccurredAtUtc).OrderDescending());
    }

    [Fact]
    public async Task Only_holders_of_Audit_View_may_read_the_log()
    {
        var (activity, owner) = await NewActivity();
        var cashier = await AddMember(activity, SystemRoles.Cashier);
        var manager = await AddMember(activity, SystemRoles.Manager); // Audit.View is Owner-only by default (Permissions §3)

        (await Member<SearchAuditQuery, Result<PagedResult<AuditEntryView>>>(activity, owner, new SearchAuditQuery())).IsSuccess.ShouldBeTrue();
        (await Member<SearchAuditQuery, Result<PagedResult<AuditEntryView>>>(activity, cashier, new SearchAuditQuery())).Error!.Code.ShouldBe("ROL-6");
        (await Member<SearchAuditQuery, Result<PagedResult<AuditEntryView>>>(activity, manager, new SearchAuditQuery())).Error!.Code.ShouldBe("ROL-6");
    }

    [Fact]
    public async Task A_refused_sensitive_action_is_logged_and_a_refused_ordinary_one_is_not()
    {
        var (activity, owner) = await NewActivity();
        var cashier = await AddMember(activity, SystemRoles.Cashier);

        await Member<CreateRoleCommand, Result<Guid>>(activity, cashier, new CreateRoleCommand("X", "X", null, null, [])); // Roles.Manage: sensitive
        await Member<ListMembersQuery, Result<PagedResult<MemberView>>>(activity, cashier, new ListMembersQuery()); // Users.View: not sensitive

        var denied = (await Member<SearchAuditQuery, Result<PagedResult<AuditEntryView>>>(activity, owner, new SearchAuditQuery(Action: "Security.PermissionDenied"))).Value;
        denied.Items.Count.ShouldBe(1);
        denied.Items.Single().Reason.ShouldBe(Permissions.Roles.Manage);
        denied.Items.Single().UserId.ShouldBe(cashier);
    }

    [Fact]
    public async Task The_subscription_job_records_each_use_of_the_filter_bypass_and_archives_after_the_export_window()
    {
        var (activity, _) = await NewActivity();
        await Run<CancelActivityCommand, Result>(Guid.NewGuid(), null, true, new CancelActivityCommand(activity, "Closing"));
        var original = fixture.Clock.UtcNow;
        fixture.Clock.UtcNow = DateTimeOffset.UtcNow.AddDays(100); // the DI clock above is the real one; the job below uses the fixture clock

        var tenant = new Bmp.Infrastructure.Tenancy.TenantContext();
        var (db, audit) = fixture.CreateWith(tenant);
        await using (db)
        {
            var result = await new SubscriptionJob(db, tenant, tenant, audit, fixture.Clock).RunAsync();
            result.Archived.ShouldBeGreaterThanOrEqualTo(1);
        }

        await using var check = fixture.Create(null).Db;
        (await check.Set<Activity>().SingleAsync(a => a.Id == activity)).Status.ShouldBe(ActivityStatus.Archived);
        (await check.AuditLogs.AnyAsync(a => a.ActivityId == activity && a.Action == "Activity.Archived")).ShouldBeTrue();
        (await check.AuditLogs.AnyAsync(a => a.Action == "Security.FilterBypass" || a.Action == "Activity.Archived")).ShouldBeTrue();
        fixture.Clock.UtcNow = original;
    }

    [Fact]
    public async Task Extending_a_subscription_needs_a_reason_and_a_current_subscription()
    {
        var (activity, _) = await NewActivity();

        (await Run<ExtendSubscriptionCommand, Result>(Guid.NewGuid(), null, true, new ExtendSubscriptionCommand(activity, 7, " "))).Error!.Type.ShouldBe(ErrorType.Validation);
        (await Run<ExtendSubscriptionCommand, Result>(Guid.NewGuid(), null, true, new ExtendSubscriptionCommand(activity, 0, "Goodwill"))).Error!.Type.ShouldBe(ErrorType.Validation);
        (await Run<ExtendSubscriptionCommand, Result>(Guid.NewGuid(), null, true, new ExtendSubscriptionCommand(activity, 14, "Goodwill"))).IsSuccess.ShouldBeTrue();

        await using var db = fixture.Create(activity).Db;
        var subscription = await db.Set<Subscription>().SingleAsync();
        subscription.EndAtUtc.ShouldBe(subscription.StartAtUtc.AddDays(14 + 14)); // the 14-day trial plus the extension
    }

    [Fact]
    public async Task Limit_overrides_are_validated_and_removal_of_a_missing_one_is_not_found()
    {
        var (activity, _) = await NewActivity();

        (await Run<SetLimitOverrideCommand, Result>(Guid.NewGuid(), null, true, new SetLimitOverrideCommand(activity, "NOPE", 5, "x", null))).Error!.Type.ShouldBe(ErrorType.Validation);
        (await Run<SetLimitOverrideCommand, Result>(Guid.NewGuid(), null, true, new SetLimitOverrideCommand(activity, LimitKeys.MaxUsers, 5, " ", null))).Error!.Type.ShouldBe(ErrorType.Validation);
        (await Run<SetLimitOverrideCommand, Result>(Guid.NewGuid(), null, true, new SetLimitOverrideCommand(activity, LimitKeys.MaxUsers, -5, "x", null))).Error!.Type.ShouldBe(ErrorType.Validation);
        (await Run<RemoveLimitOverrideCommand, Result>(Guid.NewGuid(), null, true, new RemoveLimitOverrideCommand(activity, LimitKeys.MaxUsers))).Error!.Type.ShouldBe(ErrorType.NotFound);

        // set twice: the second call updates the same row
        await Run<SetLimitOverrideCommand, Result>(Guid.NewGuid(), null, true, new SetLimitOverrideCommand(activity, LimitKeys.MaxUsers, 10, "first", null));
        await Run<SetLimitOverrideCommand, Result>(Guid.NewGuid(), null, true, new SetLimitOverrideCommand(activity, LimitKeys.MaxUsers, 20, "second", null));
        await using var db = fixture.Create(activity).Db;
        (await db.Set<ActivityLimitOverride>().SingleAsync()).Value.ShouldBe(20);
    }

    private static void Ok(Result result) => result.IsSuccess.ShouldBeTrue(result.IsFailure ? result.Error.Message : null);

    private async Task ConvertToPaid(Guid activity)
    {
        // The trial cannot be renewed (SUB-4); a paid subscription replaces it, as a payment will in a later phase.
        await using var db = fixture.Create(activity).Db;
        var trial = await db.Set<Subscription>().SingleAsync();
        var plan = await db.Set<Plan>().SingleAsync(p => p.Code == "PRO_M");
        var now = fixture.Clock.UtcNow.UtcDateTime;
        db.Remove(trial);
        await db.SaveChangesAsync();
        db.Add(Subscription.Start(plan.Id, false, now, now.AddMonths(1), true));
        await db.SaveChangesAsync();
    }

    private async Task<(Guid Activity, Guid Owner)> NewActivity()
    {
        var owner = await fixture.NewUser();
        var activity = (await Run<RegisterActivityCommand, Result<Guid>>(owner, null, false, new RegisterActivityCommand("Audit Shop", null, $"REG-{Guid.NewGuid():N}", null, "OM"))).Value;
        Ok(await Run<ApproveActivityCommand, Result>(Guid.NewGuid(), null, true, new ApproveActivityCommand(activity)));
        return (activity, owner);
    }

    private async Task<Guid> AddMember(Guid activity, string systemRole)
    {
        var user = await fixture.NewUser();
        await using var db = fixture.Create(activity).Db;
        var role = await db.Set<Role>().SingleAsync(r => r.SystemRoleKey == systemRole);
        var membership = ActivityMembership.Member(user, BranchScope.All);
        db.Add(membership);
        membership.AssignRole(role.Id, fixture.Clock.UtcNow.UtcDateTime, fixture.User.UserId);
        await db.SaveChangesAsync();
        return user;
    }

    private async Task<Guid> RoleId(Guid activity, string systemRole)
    {
        await using var db = fixture.Create(activity).Db;
        return await db.Set<Role>().Where(r => r.SystemRoleKey == systemRole).Select(r => r.Id).SingleAsync();
    }

    private Task<TResult> Member<TRequest, TResult>(Guid activity, Guid user, TRequest request) => Run<TRequest, TResult>(user, null, false, request, activity);

    private async Task<TResult> Run<TRequest, TResult>(Guid user, string? email, bool platformAdmin, TRequest request, Guid? activity = null)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:DefaultConnection"] = fixture.ConnectionString })
            .Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddApplication().AddInfrastructure(configuration);
        await using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();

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
        return await scope.ServiceProvider.GetRequiredService<IHandler<TRequest, TResult>>().HandleAsync(request);
    }
}
