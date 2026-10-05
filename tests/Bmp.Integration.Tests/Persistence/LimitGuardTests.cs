using Bmp.Application.Authorization;
using Bmp.Application.Limits;
using Bmp.Domain.Common;
using Bmp.Domain.Platform;
using Bmp.Infrastructure.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace Bmp.Integration.Tests.Persistence;

/// <summary>PLN-7, PLN-8, PLN-10: effective limits, enforcement and downgrade behaviour.</summary>
public sealed class LimitGuardTests(DbFixture fixture) : IClassFixture<DbFixture>
{
    private static readonly string[] PlanCodes = ["TRIAL", "PRO_M"];

    [Fact]
    public async Task The_plan_limit_applies_and_blocks_at_the_limit()
    {
        var id = await NewActivity("TRIAL"); // MAX_USERS = 3
        await AddMembers(id, 2);

        (await EnsureCanAdd(id)).IsSuccess.ShouldBeTrue();

        await AddMembers(id, 1);
        var blocked = await EnsureCanAdd(id);
        blocked.Error!.Code.ShouldBe("PLN-8");
        blocked.Error.Type.ShouldBe(ErrorType.BusinessRule);
        blocked.Error.Details!["Max"].ShouldBe(["3"]);
        blocked.Error.Details["Used"].ShouldBe(["3"]);
    }

    [Fact]
    public async Task Adding_several_at_once_is_checked_as_a_whole()
    {
        var id = await NewActivity("TRIAL");
        await AddMembers(id, 1);

        (await EnsureCanAdd(id, adding: 2)).IsSuccess.ShouldBeTrue();
        (await EnsureCanAdd(id, adding: 3)).IsFailure.ShouldBeTrue();
    }

    [Fact]
    public async Task An_unlimited_plan_never_blocks()
    {
        var id = await NewActivity("PRO_M"); // MAX_USERS = -1
        await AddMembers(id, 4);

        var status = (await Status(id)).Value;

        status.IsUnlimited.ShouldBeTrue();
        status.Remaining.ShouldBeNull();
        (await EnsureCanAdd(id, adding: 1000)).IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public async Task An_override_beats_the_plan_in_both_directions()
    {
        var id = await NewActivity("TRIAL");
        await AddMembers(id, 3);
        (await EnsureCanAdd(id)).IsFailure.ShouldBeTrue();

        await AddOverride(id, 10, expires: null);
        (await EnsureCanAdd(id)).IsSuccess.ShouldBeTrue();

        var other = await NewActivity("PRO_M");
        await AddMembers(other, 2);
        await AddOverride(other, 2, expires: null);
        (await EnsureCanAdd(other)).IsFailure.ShouldBeTrue();
    }

    [Fact]
    public async Task An_unlimited_override_and_an_expired_one_behave_as_documented()
    {
        var id = await NewActivity("TRIAL");
        await AddMembers(id, 3);
        await AddOverride(id, -1, expires: null);
        (await EnsureCanAdd(id, adding: 50)).IsSuccess.ShouldBeTrue();

        var expired = await NewActivity("TRIAL");
        await AddMembers(expired, 3);
        await AddOverride(expired, 100, expires: fixture.Clock.UtcNow.UtcDateTime.AddDays(-1));
        (await EnsureCanAdd(expired)).IsFailure.ShouldBeTrue(); // back to the plan's 3
    }

    [Fact]
    public async Task After_a_downgrade_existing_data_stays_and_creation_stays_blocked_until_under_the_limit()
    {
        var id = await NewActivity("TRIAL"); // limit 3
        await AddMembers(id, 5); // e.g. left over from a bigger plan

        var status = (await Status(id)).Value;
        status.Used.ShouldBe(5);
        status.Remaining.ShouldBe(0);
        (await EnsureCanAdd(id)).IsFailure.ShouldBeTrue();

        await Deactivate(id, 3); // back to 2 active members
        (await EnsureCanAdd(id)).IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public async Task Only_active_members_count()
    {
        var id = await NewActivity("TRIAL");
        await AddMembers(id, 3);
        await Deactivate(id, 1);

        (await Status(id)).Value.Used.ShouldBe(2);
    }

    [Fact]
    public async Task Without_a_current_subscription_nothing_can_be_added()
    {
        var id = fixture.NewTenant(); // registered, never approved: no subscription

        var result = await EnsureCanAdd(id);

        result.Error!.Code.ShouldBe("PLN-7");
    }

    [Fact]
    public async Task A_limit_without_a_registered_counter_is_a_programming_error()
    {
        var id = await NewActivity("TRIAL");

        await Should.ThrowAsync<InvalidOperationException>(() => Guard(id, out _).GetAsync(LimitKeys.MaxProducts));
    }

    private Task<Result> EnsureCanAdd(Guid id, int adding = 1) =>
        Run(id, guard => guard.EnsureCanAddAsync(LimitKeys.MaxUsers, adding));

    private async Task<Result<LimitStatus>> Status(Guid id) => await Run(id, guard => guard.GetAsync(LimitKeys.MaxUsers));

    private async Task<T> Run<T>(Guid id, Func<ILimitGuard, Task<T>> action)
    {
        var guard = Guard(id, out var db);
        await using (db)
        {
            return await action(guard);
        }
    }

    private LimitGuard Guard(Guid id, out TestDbContext db)
    {
        var tenant = new TenantContext();
        tenant.Begin(id);
        db = fixture.CreateWith(tenant).Db;
        return new LimitGuard(db, fixture.Clock, [new MemberLimitCounter(db)]);
    }

    private async Task<Guid> NewActivity(string planCode)
    {
        var id = fixture.NewTenant();
        await using var db = fixture.Create(id).Db;
        var plan = await db.Set<Plan>().SingleAsync(p => p.Code == planCode);
        var start = fixture.Clock.UtcNow.UtcDateTime;
        db.Add(Subscription.Start(plan.Id, isTrial: planCode == "TRIAL", start, start.AddDays(14), autoRenew: false));
        await db.SaveChangesAsync();
        return id;
    }

    private async Task AddMembers(Guid id, int count)
    {
        for (var i = 0; i < count; i++)
        {
            var userId = await fixture.NewUser();
            await using var db = fixture.Create(id).Db;
            db.Add(ActivityMembership.Member(userId, BranchScope.All));
            await db.SaveChangesAsync();
        }
    }

    private async Task Deactivate(Guid id, int count)
    {
        await using var db = fixture.Create(id).Db;
        foreach (var member in await db.Set<ActivityMembership>().Where(m => m.Status == MembershipStatus.Active).Take(count).ToListAsync())
        {
            member.Deactivate(fixture.Clock.UtcNow.UtcDateTime, fixture.User.UserId);
        }

        await db.SaveChangesAsync();
    }

    private async Task AddOverride(Guid id, long value, DateTime? expires)
    {
        await using var db = fixture.Create(id).Db;
        db.Add(ActivityLimitOverride.Create(LimitKeys.MaxUsers, value, "Agreed with the customer", expires));
        await db.SaveChangesAsync();
    }
}
