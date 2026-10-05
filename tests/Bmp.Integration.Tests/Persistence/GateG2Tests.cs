using Bmp.Application.Activities;
using Bmp.Application.Authorization;
using Bmp.Application.Invitations;
using Bmp.Application.Querying;
using Bmp.Application.Subscriptions;
using Bmp.Application.Users;
using Bmp.Domain.Common;
using Bmp.Domain.Platform;
using Bmp.Infrastructure.Tenancy;
using Bmp.Integration.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Bmp.Integration.Tests.Persistence;

/// <summary>
/// Exit gate G2: register, approve, trial, invite, expire, suspend works end to end, through the real pipeline, and
/// running the subscription job twice changes nothing the second time.
/// </summary>
public sealed class GateG2Tests(DbFixture fixture) : IClassFixture<DbFixture>, IDisposable
{
    private readonly HostHarness _host = new(fixture.ConnectionString);

    public void Dispose() => _host.Dispose();

    [Fact]
    public async Task Register_approve_trial_invite_expire_suspend()
    {
        // register: a pending Activity that cannot run member commands yet (ACT-4)
        var owner = await fixture.NewUser();
        var activity = (await _host.Run<RegisterActivityCommand, Result<Guid>>(owner, new RegisterActivityCommand("G2 Shop", null, $"REG-{Guid.NewGuid():N}", null, "OM"))).Value;
        var sales = await RoleId(activity, SystemRoles.Sales);
        var invitee = await fixture.NewUser($"g2-{Guid.NewGuid():N}@test.local");

        var early = await _host.Run<InviteMemberCommand, Result<InvitationLink>>(owner, new InviteMemberCommand(invitee.Email, [sales], BranchScope.All), activity);
        early.Error!.Code.ShouldBe("ACT-4"); // the state gate is the outermost decorator, so it answers before the module gate
        (await Status(activity)).ShouldBe(ActivityStatus.PendingApproval);

        // approve: the Platform Admin approves, the 14-day trial starts with the trial plan's modules (CN-002)
        (await _host.Run<ApproveActivityCommand, Result>(Guid.NewGuid(), new ApproveActivityCommand(activity), platformAdmin: true)).IsSuccess.ShouldBeTrue();
        var trial = await Subscription(activity);
        trial.Status.ShouldBe(SubscriptionStatus.Trial);
        (trial.EndAtUtc - trial.StartAtUtc).TotalDays.ShouldBe(14, 0.001);
        (await Status(activity)).ShouldBe(ActivityStatus.Active);

        // invite: the owner invites, the invitee accepts, the team has two members
        var link = (await _host.Run<InviteMemberCommand, Result<InvitationLink>>(owner, new InviteMemberCommand(invitee.Email, [sales], BranchScope.All), activity)).Value;
        (await _host.Run<AcceptInvitationCommand, Result<AcceptedInvitation>>(invitee.Id, new AcceptInvitationCommand(link.Token), email: invitee.Email)).IsSuccess.ShouldBeTrue();
        var members = (await _host.Run<ListMembersQuery, Result<PagedResult<MemberView>>>(owner, new ListMembersQuery(), activity)).Value;
        members.TotalCount.ShouldBe(2);

        // expire: the trial ends, grace keeps everything working (SUB-5) ...
        fixture.Clock.UtcNow = new DateTimeOffset(trial.EndAtUtc, TimeSpan.Zero).AddMinutes(1);
        (await RunJob()).EnteredGrace.ShouldBeGreaterThanOrEqualTo(1);
        (await Subscription(activity)).Status.ShouldBe(SubscriptionStatus.GracePeriod);
        (await Status(activity)).ShouldBe(ActivityStatus.Active);
        (await _host.Run<InviteMemberCommand, Result<InvitationLink>>(owner, new InviteMemberCommand($"late-{Guid.NewGuid():N}@test.local", [sales], BranchScope.All), activity))
            .IsSuccess.ShouldBeTrue();

        // ... and when the grace ends the subscription expires and the Activity is suspended (SUB-6)
        fixture.Clock.UtcNow = new DateTimeOffset(trial.EndAtUtc, TimeSpan.Zero).AddDays(Domain.Platform.Subscription.GraceDays).AddMinutes(1);
        (await RunJob()).Expired.ShouldBeGreaterThanOrEqualTo(1);
        (await Subscription(activity)).Status.ShouldBe(SubscriptionStatus.Expired);
        (await Status(activity)).ShouldBe(ActivityStatus.Suspended);

        // suspend: read-only (ACT-6), nothing deleted
        (await _host.Run<InviteMemberCommand, Result<InvitationLink>>(owner, new InviteMemberCommand($"blocked-{Guid.NewGuid():N}@test.local", [sales], BranchScope.All), activity))
            .Error!.Code.ShouldBe("ACT-6");
        (await _host.Run<ListMembersQuery, Result<PagedResult<MemberView>>>(owner, new ListMembersQuery(), activity)).Value.TotalCount.ShouldBe(2);

        // the job twice: the second run changes nothing
        (await RunJob()).ChangedNothing.ShouldBeTrue();

        // the trail of the whole journey is in this Activity's audit log
        await using var db = fixture.Create(null).Db;
        var actions = await db.AuditLogs.Where(a => a.ActivityId == activity).Select(a => a.Action).ToListAsync();
        actions.ShouldContain("Activity.Registered");
        actions.ShouldContain("Activity.Approved");
        actions.ShouldContain("Invitation.Created");
        actions.ShouldContain("Invitation.Accepted");
        actions.ShouldContain("Subscription.GracePeriodStarted");
        actions.ShouldContain("Subscription.Expired");
        actions.ShouldContain("Activity.Suspended");
    }

    [Fact]
    public async Task Running_the_subscription_job_twice_changes_nothing_the_second_time()
    {
        var activity = await ApprovedActivity();
        var end = (await Subscription(activity)).EndAtUtc;
        fixture.Clock.UtcNow = new DateTimeOffset(end, TimeSpan.Zero).AddDays(30);

        await RunJob();
        var afterFirst = await Snapshot(activity);
        var second = await RunJob();
        var afterSecond = await Snapshot(activity);

        second.ChangedNothing.ShouldBeTrue();
        afterSecond.ShouldBe(afterFirst);
    }

    private async Task<Guid> ApprovedActivity()
    {
        var owner = await fixture.NewUser();
        var activity = (await _host.Run<RegisterActivityCommand, Result<Guid>>(owner, new RegisterActivityCommand("G2 Twice", null, $"REG-{Guid.NewGuid():N}", null, "OM"))).Value;
        (await _host.Run<ApproveActivityCommand, Result>(Guid.NewGuid(), new ApproveActivityCommand(activity), platformAdmin: true)).IsSuccess.ShouldBeTrue();
        return activity;
    }

    private async Task<SubscriptionJobResult> RunJob()
    {
        var tenant = new TenantContext();
        var (db, audit) = fixture.CreateWith(tenant);
        await using (db)
        {
            return await new SubscriptionJob(db, tenant, tenant, audit, fixture.Clock).RunAsync();
        }
    }

    private async Task<string> Snapshot(Guid activity)
    {
        await using var db = fixture.Create(activity).Db;
        var subscription = await db.Set<Subscription>().AsNoTracking().SingleAsync();
        var status = await db.Set<Activity>().Where(a => a.Id == activity).Select(a => a.Status).SingleAsync();
        var audit = await db.AuditLogs.CountAsync(a => a.ActivityId == activity);
        return $"{subscription.Status}|{subscription.GraceEndsAtUtc:o}|{subscription.ExpiredAtUtc:o}|{status}|{audit}|{Convert.ToHexString(subscription.RowVersion)}";
    }

    private async Task<Subscription> Subscription(Guid activity)
    {
        await using var db = fixture.Create(activity).Db;
        return await db.Set<Subscription>().AsNoTracking().SingleAsync();
    }

    private async Task<ActivityStatus> Status(Guid activity)
    {
        await using var db = fixture.Create(null).Db;
        return await db.Set<Activity>().Where(a => a.Id == activity).Select(a => a.Status).SingleAsync();
    }

    private async Task<Guid> RoleId(Guid activity, string systemRole)
    {
        await using var db = fixture.Create(activity).Db;
        return await db.Set<Role>().Where(r => r.SystemRoleKey == systemRole).Select(r => r.Id).SingleAsync();
    }
}
