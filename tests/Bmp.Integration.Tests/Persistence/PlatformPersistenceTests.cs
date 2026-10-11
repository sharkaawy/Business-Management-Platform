using Bmp.Application.Authorization;
using Bmp.Domain.Platform;
using Bmp.Infrastructure.Identity;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Bmp.Integration.Tests.Persistence;

/// <summary>ERD §3 constraints on the real schema: USR-2, ROL-3, ROL-7, §13.3 history, seeds (Phase 1.11 subset).</summary>
public sealed class PlatformPersistenceTests(DbFixture fixture) : IClassFixture<DbFixture>
{
    private readonly Guid _tenant = fixture.NewTenant();

    [Fact]
    public async Task Catalogue_seed_matches_the_code()
    {
        await using var db = fixture.Create(null).Db;

        (await db.Set<Permission>().CountAsync()).ShouldBe(Permissions.All.Count);
        (await db.Set<Module>().CountAsync()).ShouldBe(ModuleCodes.All.Count);
        (await db.Set<ModuleDependency>().CountAsync()).ShouldBe(ModuleCodes.All.Sum(m => m.DependsOn.Count));
        (await db.Set<Currency>().SingleAsync(c => c.Code == "OMR")).DecimalPlaces.ShouldBe((byte)3);
    }

    [Fact]
    public async Task An_Activity_has_at_most_one_current_subscription()
    {
        // SUB-1: a second Trial, Active or GracePeriod subscription is refused by the database; an ended one is fine.
        await using var db = fixture.Create(_tenant).Db;
        var plan = await db.Set<Plan>().FirstAsync();
        var start = fixture.Clock.UtcNow.UtcDateTime;
        db.Add(Subscription.Start(plan.Id, isTrial: false, start, start.AddDays(30), autoRenew: false));
        await db.SaveChangesAsync();

        db.Add(Subscription.Start(plan.Id, isTrial: false, start, start.AddDays(30), autoRenew: false));
        await Should.ThrowAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }

    [Fact]
    public async Task Membership_roles_and_history_round_trip()
    {
        var userId = await NewUser();
        Guid membershipId;
        Guid roleId;

        await using (var db = fixture.Create(_tenant).Db)
        {
            var role = Role.CreateCustom("SALES", "Sales", "المبيعات", 10m);
            role.Grant(Permissions.Invoices.View);
            role.Grant(Permissions.Invoices.Create);
            db.Add(role);

            var membership = ActivityMembership.Member(userId, BranchScope.Assigned);
            db.Add(membership);
            await db.SaveChangesAsync();

            membership.AssignRole(role.Id, fixture.Clock.UtcNow.UtcDateTime, fixture.User.UserId);
            membership.RemoveRole(role.Id, fixture.Clock.UtcNow.UtcDateTime, fixture.User.UserId);
            membership.AssignRole(role.Id, fixture.Clock.UtcNow.UtcDateTime, fixture.User.UserId);
            await db.SaveChangesAsync();

            membershipId = membership.Id;
            roleId = role.Id;
        }

        await using var check = fixture.Create(_tenant).Db;
        var saved = await check.Set<ActivityMembership>().Include(m => m.Roles).SingleAsync(m => m.Id == membershipId);
        saved.Roles.Count.ShouldBe(2);
        saved.ActiveRoleIds.ShouldBe([roleId]);
        saved.PermissionVersion.ShouldBe(4);

        var savedRole = await check.Set<Role>().Include(r => r.Permissions).SingleAsync(r => r.Id == roleId);
        savedRole.Permissions.Select(p => p.PermissionCode).ShouldBe([Permissions.Invoices.View, Permissions.Invoices.Create], ignoreOrder: true);
        savedRole.Permissions.ShouldAllBe(p => p.ActivityId == _tenant);
    }

    [Fact]
    public async Task An_Activity_has_at_most_one_primary_owner()
    {
        await using var db = fixture.Create(_tenant).Db;
        db.Add(ActivityMembership.PrimaryOwner(await NewUser()));
        await db.SaveChangesAsync();

        db.Add(ActivityMembership.PrimaryOwner(await NewUser()));
        var error = await Should.ThrowAsync<DbUpdateException>(() => db.SaveChangesAsync());
        error.InnerException.ShouldBeOfType<SqlException>().Number.ShouldBe(2601); // unique index
    }

    [Fact]
    public async Task A_user_has_one_membership_per_Activity()
    {
        var userId = await NewUser();
        await using var db = fixture.Create(_tenant).Db;
        db.Add(ActivityMembership.Member(userId, BranchScope.All));
        await db.SaveChangesAsync();

        db.Add(ActivityMembership.Member(userId, BranchScope.All));
        await Should.ThrowAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }

    [Fact]
    public async Task Unknown_permission_codes_are_rejected_by_the_database()
    {
        await using var db = fixture.Create(_tenant).Db;
        var role = Role.CreateCustom($"R{Guid.NewGuid():N}"[..20], "R", null, null);
        role.Grant("Invoices.Teleport");
        db.Add(role);

        var error = await Should.ThrowAsync<DbUpdateException>(() => db.SaveChangesAsync());
        error.InnerException.ShouldBeOfType<SqlException>().Number.ShouldBe(547);
    }

    [Fact]
    public async Task Memberships_are_tenant_filtered()
    {
        var other = fixture.NewTenant();
        var userId = await NewUser();
        await using (var db = fixture.Create(other).Db)
        {
            db.Add(ActivityMembership.Member(userId, BranchScope.All));
            await db.SaveChangesAsync();
        }

        await using var mine = fixture.Create(_tenant).Db;
        (await mine.Set<ActivityMembership>().AnyAsync(m => m.UserId == userId)).ShouldBeFalse();
    }

    [Fact]
    public async Task Registration_number_is_unique_platform_wide()
    {
        await using var db = fixture.Create(null).Db;
        db.Add(Activity.Register("A", null, "CR-DUP-1", null, "OM", "OMR", "Asia/Muscat", "ar-OM"));
        await db.SaveChangesAsync();

        db.Add(Activity.Register("B", null, "CR-DUP-1", null, "OM", "OMR", "Asia/Muscat", "ar-OM"));
        await Should.ThrowAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }

    private async Task<Guid> NewUser()
    {
        await using var db = fixture.Create(null).Db;
        var user = new AppUser { Id = Guid.NewGuid(), FullName = "Test User" };
        user.UserName = user.Email = $"{user.Id:N}@test.local";
        user.NormalizedUserName = user.NormalizedEmail = user.UserName.ToUpperInvariant();
        db.Users.Add(user);
        await db.SaveChangesAsync();
        return user.Id;
    }
}
