using Bmp.Application.Abstractions;
using Bmp.Application.Invitations;
using Bmp.Domain.Platform;
using Bmp.Infrastructure.Tenancy;
using Bmp.Integration.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Bmp.Integration.Tests.Persistence;

/// <summary>ACT-4, ACT-6, ACT-9: a non-writable Activity rejects tenant writes in one place, the DbContext.</summary>
public sealed class ReadOnlyEnforcementTests(DbFixture fixture) : IClassFixture<DbFixture>
{
    [Fact]
    public async Task A_suspended_Activity_rejects_inserts_but_still_reads()
    {
        var id = await ActivityIn(ActivityStatus.Active);
        await AddRole(id, "BEFORE");
        await Change(id, a => a.Suspend("Unpaid"));

        await Should.ThrowAsync<ActivityReadOnlyException>(() => AddRole(id, "AFTER"));

        await using var db = fixture.Create(id).Db;
        (await db.Set<Role>().Select(r => r.Code).ToListAsync()).ShouldBe(["BEFORE"]);
    }

    [Fact]
    public async Task Updates_and_deletes_of_existing_rows_are_rejected_too()
    {
        var id = await ActivityIn(ActivityStatus.Active);
        await AddRole(id, "R1");
        await Change(id, a => a.Suspend("Unpaid"));

        await using (var db = fixture.Create(id).Db)
        {
            (await db.Set<Role>().SingleAsync()).Deactivate();
            await Should.ThrowAsync<ActivityReadOnlyException>(() => db.SaveChangesAsync());
        }

        await using (var db = fixture.Create(id).Db)
        {
            db.Remove(await db.Set<Role>().SingleAsync());
            await Should.ThrowAsync<ActivityReadOnlyException>(() => db.SaveChangesAsync());
        }

        await using var check = fixture.Create(id).Db;
        (await check.Set<Role>().SingleAsync()).Status.ShouldBe(RoleStatus.Active);
    }

    [Theory]
    [InlineData(ActivityStatus.Active)]
    [InlineData(ActivityStatus.PendingApproval)]
    public async Task Active_and_pending_Activities_accept_writes(ActivityStatus status)
    {
        var id = await ActivityIn(status);

        await AddRole(id, "OK"); // ACT-4: a pending Activity still edits its own profile, settings and members
    }

    [Fact]
    public async Task Cancelled_and_rejected_Activities_are_not_writable()
    {
        var cancelled = await ActivityIn(ActivityStatus.Active);
        await Change(cancelled, a => a.Cancel("Closing", fixture.Clock.UtcNow.UtcDateTime));
        var rejected = await ActivityIn(ActivityStatus.PendingApproval);
        await Change(rejected, a => a.Reject("Invalid registration"));

        await Should.ThrowAsync<ActivityReadOnlyException>(() => AddRole(cancelled, "X"));
        await Should.ThrowAsync<ActivityReadOnlyException>(() => AddRole(rejected, "X"));
    }

    [Fact]
    public async Task Platform_operations_may_write_to_a_suspended_Activity()
    {
        var id = await ActivityIn(ActivityStatus.Active);
        await Change(id, a => a.Suspend("Unpaid"));

        var tenant = new TenantContext();
        using var _ = tenant.BeginPlatform(id);
        var (db, _) = fixture.CreateWith(tenant);
        await using (db)
        {
            db.Add(Role.CreateCustom("PLATFORM", "Platform", null, null));
            await db.SaveChangesAsync();
        }

        tenant.IsPlatformOperation.ShouldBeTrue();
    }

    [Fact]
    public async Task The_exemption_ends_with_the_scope()
    {
        var id = await ActivityIn(ActivityStatus.Active);
        var tenant = new TenantContext();

        using (tenant.BeginPlatform(id))
        {
            tenant.IsPlatformOperation.ShouldBeTrue();
        }

        tenant.IsPlatformOperation.ShouldBeFalse();
        using (tenant.Begin(id))
        {
            tenant.IsPlatformOperation.ShouldBeFalse();
        }
    }

    [Fact]
    public async Task Reactivation_makes_the_Activity_writable_again()
    {
        var id = await ActivityIn(ActivityStatus.Active);
        await Change(id, a => a.Suspend("Unpaid"));
        await Should.ThrowAsync<ActivityReadOnlyException>(() => AddRole(id, "X"));

        await Change(id, a => a.Reactivate());

        await AddRole(id, "X");
    }

    [Fact]
    public async Task Saves_that_touch_no_tenant_data_are_not_blocked()
    {
        var id = await ActivityIn(ActivityStatus.Active);
        await Change(id, a => a.Suspend("Unpaid"));

        await Change(id, a => a.Reactivate()); // the Activity row itself is not tenant data
    }

    [Fact]
    public async Task A_member_cannot_join_a_suspended_Activity_by_accepting_an_invitation()
    {
        var id = await ActivityIn(ActivityStatus.Active);
        fixture.AddTrial(id);
        var (token, hash) = InvitationTokens.Generate(id);
        await using (var db = fixture.Create(id).Db)
        {
            var role = Role.CreateCustom("INV", "Invited", null, null);
            db.Add(role);
            db.Add(Invitation.Create("joiner@test.local", hash, fixture.Clock.UtcNow.UtcDateTime.AddDays(7), BranchScope.All, [role.Id]));
            await db.SaveChangesAsync();
        }

        await Change(id, a => a.Suspend("Unpaid"));
        var userId = await fixture.NewUser();

        var tenant = new TenantContext();
        var (accept, audit) = fixture.CreateWith(tenant);
        await using (accept)
        {
            var handler = new AcceptInvitationHandler(accept, tenant, new FakeUser { UserId = userId, Email = "joiner@test.local" }, fixture.Clock, fixture.GuardFor(accept), audit);
            await Should.ThrowAsync<ActivityReadOnlyException>(() => handler.HandleAsync(new AcceptInvitationCommand(token)));
        }

        await Change(id, a => a.Reactivate());
        await using var check = fixture.Create(id).Db;
        (await check.Set<ActivityMembership>().AnyAsync(m => m.UserId == userId)).ShouldBeFalse();
    }

    private async Task<Guid> ActivityIn(ActivityStatus status)
    {
        var id = fixture.NewTenant(); // PendingApproval
        if (status == ActivityStatus.Active)
        {
            await Change(id, a => a.Approve(fixture.User.UserId, fixture.Clock.UtcNow.UtcDateTime));
        }

        return id;
    }

    private async Task Change(Guid id, Func<Activity, Bmp.Domain.Common.Result> transition)
    {
        await using var db = fixture.Create(null).Db;
        transition(await db.Set<Activity>().SingleAsync(a => a.Id == id)).IsSuccess.ShouldBeTrue();
        await db.SaveChangesAsync();
    }

    private async Task AddRole(Guid id, string code)
    {
        await using var db = fixture.Create(id).Db;
        db.Add(Role.CreateCustom(code, code, null, null));
        await db.SaveChangesAsync();
    }
}
