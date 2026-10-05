using Bmp.Application.Authorization;
using Bmp.Application.Subscriptions;
using Bmp.Domain.Common;
using Bmp.Domain.Platform;
using Bmp.Infrastructure.Persistence;
using Bmp.Infrastructure.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace Bmp.Integration.Tests.Persistence;

/// <summary>SUB-1..9, ACT-6/7, PLN-10, CN-002: trial at approval, the idempotent job, renewal and plan changes.</summary>
public sealed class SubscriptionFlowTests(DbFixture fixture) : IClassFixture<DbFixture>
{
    private static readonly DateTime T0 = new(2026, 10, 5, 8, 0, 0, DateTimeKind.Utc);

    [Fact]
    public async Task Approval_starts_a_14_day_trial_with_the_trial_plans_modules()
    {
        fixture.Clock.UtcNow = T0;
        var id = fixture.NewTenant();

        (await Approve(id)).IsSuccess.ShouldBeTrue();

        var subscription = (await Subscriptions(id)).Single();
        subscription.Status.ShouldBe(SubscriptionStatus.Trial);
        subscription.EndAtUtc.ShouldBe(T0.AddDays(14));
        var enabled = await Enabled(id);
        enabled.ShouldContain(ModuleCodes.Sales);
        enabled.ShouldContain(ModuleCodes.SalesOrders);
        enabled.ShouldNotContain(ModuleCodes.OnlinePayments); // no live gateway during a trial
        await using var db = fixture.Create(null).Db;
        (await db.Set<Activity>().SingleAsync(a => a.Id == id)).TrialUsedAtUtc.ShouldBe(T0);

        (await Approve(id)).IsFailure.ShouldBeTrue(); // not twice, so no second trial
        (await Subscriptions(id)).Count.ShouldBe(1);
    }

    [Fact]
    public async Task The_job_moves_a_subscription_through_grace_to_expiry_and_suspends_the_Activity_without_deleting_anything()
    {
        fixture.Clock.UtcNow = T0;
        var id = await ApprovedActivity();

        fixture.Clock.UtcNow = T0.AddDays(13);
        await RunJob();
        (await Subscriptions(id)).Single().Status.ShouldBe(SubscriptionStatus.Trial);

        fixture.Clock.UtcNow = T0.AddDays(14);
        await RunJob();
        (await Subscriptions(id)).Single().Status.ShouldBe(SubscriptionStatus.GracePeriod);
        (await ActivityStatus(id)).ShouldBe(Domain.Platform.ActivityStatus.Active); // everything still works in grace

        fixture.Clock.UtcNow = T0.AddDays(21);
        await RunJob();
        (await Subscriptions(id)).Single().Status.ShouldBe(SubscriptionStatus.Expired);
        (await ActivityStatus(id)).ShouldBe(Domain.Platform.ActivityStatus.Suspended);
        (await Enabled(id)).ShouldContain(ModuleCodes.Sales); // data and modules are kept (SUB-6)
    }

    [Fact]
    public async Task Running_the_job_twice_changes_nothing_the_second_time()
    {
        fixture.Clock.UtcNow = T0;
        var id = await ApprovedActivity();
        fixture.Clock.UtcNow = T0.AddDays(30);

        var first = await RunJob();
        var second = await RunJob();

        // The job is global, so other tests' Activities in this database may be due too: judge this one by its own trail.
        first.EnteredGrace.ShouldBeGreaterThanOrEqualTo(1);
        first.Expired.ShouldBeGreaterThanOrEqualTo(1);
        second.ChangedNothing.ShouldBeTrue();
        var audit = await AuditActions(id);
        audit.Count(a => a == "Subscription.Expired").ShouldBe(1);
        audit.Count(a => a == "Subscription.GracePeriodStarted").ShouldBe(1);
    }

    [Fact]
    public async Task Two_jobs_running_at_once_apply_each_transition_once()
    {
        fixture.Clock.UtcNow = T0;
        var id = await ApprovedActivity();
        fixture.Clock.UtcNow = T0.AddDays(30);

        var results = await Task.WhenAll(RunJob(), RunJob());

        results.Sum(r => r.Expired).ShouldBeGreaterThanOrEqualTo(1);
        (await Subscriptions(id)).Single().Status.ShouldBe(SubscriptionStatus.Expired);
        (await AuditActions(id)).Count(a => a == "Subscription.Expired").ShouldBe(1);
        (await AuditActions(id)).Count(a => a == "Subscription.GracePeriodStarted").ShouldBe(1);
    }

    [Fact]
    public async Task The_job_leaves_other_Activities_alone()
    {
        fixture.Clock.UtcNow = T0;
        var due = await ApprovedActivity();
        fixture.Clock.UtcNow = T0.AddDays(10);
        var later = await ApprovedActivity(); // trial ends T0+24
        fixture.Clock.UtcNow = T0.AddDays(15);

        await RunJob();

        (await Subscriptions(due)).Single().Status.ShouldBe(SubscriptionStatus.GracePeriod);
        (await Subscriptions(later)).Single().Status.ShouldBe(SubscriptionStatus.Trial);
    }

    [Fact]
    public async Task A_renewal_after_expiry_restarts_from_the_payment_date_and_lifts_the_expiry_suspension()
    {
        fixture.Clock.UtcNow = T0;
        var id = await PaidActivity("BASIC_M");
        fixture.Clock.UtcNow = T0.AddMonths(1).AddDays(8);
        await RunJob();
        (await ActivityStatus(id)).ShouldBe(Domain.Platform.ActivityStatus.Suspended);

        (await Renew(id)).IsSuccess.ShouldBeTrue();

        var subscription = (await Subscriptions(id)).Single();
        subscription.Status.ShouldBe(SubscriptionStatus.Active);
        subscription.StartAtUtc.ShouldBe(fixture.Clock.UtcNow.UtcDateTime);
        subscription.EndAtUtc.ShouldBe(fixture.Clock.UtcNow.UtcDateTime.AddMonths(1));
        (await ActivityStatus(id)).ShouldBe(Domain.Platform.ActivityStatus.Active);
    }

    [Fact]
    public async Task A_renewal_does_not_lift_a_suspension_an_admin_made()
    {
        fixture.Clock.UtcNow = T0;
        var id = await PaidActivity("BASIC_M");
        await using (var db = fixture.Create(null).Db)
        {
            (await db.Set<Activity>().SingleAsync(a => a.Id == id)).Suspend("Fraud review");
            await db.SaveChangesAsync();
        }

        (await Renew(id)).IsSuccess.ShouldBeTrue();

        (await ActivityStatus(id)).ShouldBe(Domain.Platform.ActivityStatus.Suspended);
    }

    [Fact]
    public async Task An_upgrade_applies_modules_at_once_and_bumps_permission_versions()
    {
        fixture.Clock.UtcNow = T0;
        var id = await PaidActivity("BASIC_M");
        var userId = await AddMember(id);
        var before = await Version(id, userId);
        (await Enabled(id)).ShouldNotContain(ModuleCodes.OnlinePayments);

        (await ChangePlan(id, "PRO_M", immediate: true)).IsSuccess.ShouldBeTrue();

        (await Enabled(id)).ShouldContain(ModuleCodes.OnlinePayments);
        (await Version(id, userId)).ShouldBeGreaterThan(before);
        (await Subscriptions(id)).Single().PendingPlanId.ShouldBeNull();
    }

    [Fact]
    public async Task A_downgrade_waits_for_the_renewal_then_drops_plan_modules_but_keeps_overrides_and_data()
    {
        fixture.Clock.UtcNow = T0;
        var id = await PaidActivity("PRO_M");
        await using (var db = fixture.Create(id).Db)
        {
            // an admin-granted module the Basic plan never had: it must survive the downgrade (M-7)
            var row = await db.Set<ActivityModule>().SingleAsync(m => m.ModuleCode == ModuleCodes.OnlinePayments);
            row.Disable(ModuleSource.AdminOverride, "Trial of the gateway ended");
            row.Enable(ModuleSource.AdminOverride, "Kept for this customer");
            await db.SaveChangesAsync();
        }

        (await ChangePlan(id, "BASIC_M", immediate: false)).IsSuccess.ShouldBeTrue();
        (await Enabled(id)).ShouldContain(ModuleCodes.SalesOrders); // not yet (SUB-7)

        (await Renew(id)).IsSuccess.ShouldBeTrue();

        var enabled = await Enabled(id);
        enabled.ShouldNotContain(ModuleCodes.SalesOrders);
        enabled.ShouldNotContain(ModuleCodes.Inventory);
        enabled.ShouldContain(ModuleCodes.OnlinePayments); // AdminOverride survives
        enabled.ShouldContain(ModuleCodes.Sales);
        await using var check = fixture.Create(id).Db;
        (await check.Set<ActivityModule>().CountAsync(m => !m.IsEnabled)).ShouldBeGreaterThan(0); // rows kept, only switched off
        (await Subscriptions(id)).Single().PlanId.ShouldBe((await PlanId("BASIC_M")));
    }

    [Fact]
    public async Task Changing_to_an_unknown_or_trial_plan_is_refused()
    {
        var id = await PaidActivity("BASIC_M");

        (await ChangePlan(id, "NOPE", true)).Error!.Code.ShouldBe("SUB-7");
        (await ChangePlan(id, "TRIAL", true)).Error!.Code.ShouldBe("SUB-7");
    }

    private async Task<Result> Approve(Guid id) => await Platform(async (db, tenant, audit) =>
        await new Bmp.Application.Activities.ApproveActivityHandler(db, tenant, tenant, audit, fixture.User, fixture.Clock)
            .HandleAsync(new Bmp.Application.Activities.ApproveActivityCommand(id)));

    private async Task<Result> Renew(Guid id) => await Platform(async (db, tenant, audit) =>
        await new RenewSubscriptionHandler(db, tenant, tenant, audit, fixture.Clock).HandleAsync(new RenewSubscriptionCommand(id)));

    private async Task<Result> ChangePlan(Guid id, string code, bool immediate) => await Platform(async (db, tenant, audit) =>
        await new ChangePlanHandler(db, tenant, tenant, audit).HandleAsync(new ChangePlanCommand(id, code, immediate)));

    private async Task<SubscriptionJobResult> RunJob()
    {
        var tenant = new TenantContext();
        var (db, audit) = fixture.CreateWith(tenant);
        await using (db)
        {
            return await new SubscriptionJob(db, tenant, tenant, audit, fixture.Clock).RunAsync();
        }
    }

    private async Task<T> Platform<T>(Func<TestDbContext, TenantContext, Bmp.Infrastructure.Auditing.AuditBuffer, Task<T>> action)
    {
        var tenant = new TenantContext();
        var (db, audit) = fixture.CreateWith(tenant);
        await using (db)
        {
            return await action(db, tenant, audit);
        }
    }

    private async Task<Guid> ApprovedActivity()
    {
        var id = fixture.NewTenant();
        (await Approve(id)).IsSuccess.ShouldBeTrue();
        return id;
    }

    /// <summary>An approved Activity on an Active paid subscription (no trial), its plan's modules applied.</summary>
    private async Task<Guid> PaidActivity(string planCode)
    {
        var id = fixture.NewTenant();
        await using (var platform = fixture.Create(null).Db)
        {
            var activity = await platform.Set<Activity>().SingleAsync(a => a.Id == id);
            activity.Approve(fixture.User.UserId, fixture.Clock.UtcNow.UtcDateTime);
            await platform.SaveChangesAsync();
        }

        var tenant = new TenantContext();
        tenant.Begin(id);
        var (db, _) = fixture.CreateWith(tenant);
        await using (db)
        {
            var planId = await PlanId(planCode);
            var start = fixture.Clock.UtcNow.UtcDateTime;
            db.Add(Subscription.Start(planId, isTrial: false, start, start.AddMonths(1), autoRenew: true));
            await PlanModuleSync.ApplyAsync(db, planId, CancellationToken.None);
            await db.SaveChangesAsync();
        }

        return id;
    }

    private async Task<Guid> PlanId(string code)
    {
        await using var db = fixture.Create(null).Db;
        return await db.Set<Plan>().Where(p => p.Code == code).Select(p => p.Id).SingleAsync();
    }

    private async Task<Guid> AddMember(Guid id)
    {
        var userId = await fixture.NewUser();
        await using var db = fixture.Create(id).Db;
        db.Add(ActivityMembership.Member(userId, BranchScope.All));
        await db.SaveChangesAsync();
        return userId;
    }

    private async Task<int> Version(Guid id, Guid userId)
    {
        await using var db = fixture.Create(id).Db;
        return await db.Set<ActivityMembership>().Where(m => m.UserId == userId).Select(m => m.PermissionVersion).SingleAsync();
    }

    private async Task<List<Subscription>> Subscriptions(Guid id)
    {
        await using var db = fixture.Create(id).Db;
        return await db.Set<Subscription>().AsNoTracking().ToListAsync();
    }

    private async Task<List<string>> Enabled(Guid id)
    {
        await using var db = fixture.Create(id).Db;
        return await db.Set<ActivityModule>().Where(m => m.IsEnabled).Select(m => m.ModuleCode).ToListAsync();
    }

    private async Task<Domain.Platform.ActivityStatus> ActivityStatus(Guid id)
    {
        await using var db = fixture.Create(null).Db;
        return await db.Set<Activity>().Where(a => a.Id == id).Select(a => a.Status).SingleAsync();
    }

    private async Task<List<string>> AuditActions(Guid id)
    {
        await using var db = fixture.Create(null).Db;
        return await db.AuditLogs.Where(a => a.ActivityId == id).Select(a => a.Action).ToListAsync();
    }
}
