using Bmp.Application.Authorization;
using Bmp.Domain.Platform;
using Bmp.Infrastructure.Authorization;
using Bmp.Infrastructure.Identity;
using Bmp.Infrastructure.Tenancy;
using Bmp.Integration.Tests.Infrastructure;
using Microsoft.Extensions.Caching.Memory;

namespace Bmp.Integration.Tests.Persistence;

/// <summary>ROL-1, ROL-2, ROL-7, USR-5: effective permissions and the PermissionVersion cache (R5).</summary>
public sealed class PermissionServiceTests(DbFixture fixture) : IClassFixture<DbFixture>
{
    private readonly Guid _tenant = fixture.NewTenant();
    private readonly MemoryCache _cache = new(new MemoryCacheOptions());

    [Fact]
    public async Task Permissions_are_the_union_of_active_roles_limited_to_enabled_modules()
    {
        var (userId, membershipId) = await SeedMember(Permissions.Invoices.View, Permissions.Products.View);

        var access = await Access(userId);

        access.ShouldNotBeNull();
        access.MembershipId.ShouldBe(membershipId);
        access.Has(Permissions.Invoices.View).ShouldBeTrue();
        access.Has(Permissions.Products.View).ShouldBeFalse(); // PRODUCTS is not enabled
        access.Has(Permissions.Invoices.Create).ShouldBeFalse(); // never granted
    }

    [Fact]
    public async Task A_deactivated_member_loses_access_on_the_next_request()
    {
        var (userId, membershipId) = await SeedMember(Permissions.Invoices.View);
        (await Access(userId)).ShouldNotBeNull();

        await using (var db = fixture.Create(_tenant).Db)
        {
            var membership = await db.FindAsync<ActivityMembership>(membershipId);
            membership!.Deactivate(fixture.Clock.UtcNow.UtcDateTime, fixture.User.UserId);
            await db.SaveChangesAsync();
        }

        (await Access(userId)).ShouldBeNull();
    }

    [Fact]
    public async Task Changing_a_role_takes_effect_through_the_version_bump_not_cache_expiry()
    {
        var (userId, membershipId) = await SeedMember(Permissions.Invoices.View);
        (await Access(userId))!.Has(Permissions.Invoices.Create).ShouldBeFalse();

        await using (var db = fixture.Create(_tenant).Db)
        {
            var membership = await db.FindAsync<ActivityMembership>(membershipId);
            var code = $"R-{membershipId.ToString("N")[..12]}";
            var role = db.Set<Role>().Single(r => r.Code == code);
            db.Entry(role).Collection(r => r.Permissions).Load();
            role.Grant(Permissions.Invoices.Create);
            membership!.BumpPermissionVersion();
            await db.SaveChangesAsync();
        }

        (await Access(userId))!.Has(Permissions.Invoices.Create).ShouldBeTrue();
    }

    [Fact]
    public async Task A_user_outside_the_Activity_has_no_access()
    {
        await SeedMember(Permissions.Invoices.View);

        (await Access(await NewUser())).ShouldBeNull();
    }

    private async Task<Application.Abstractions.MemberAccess?> Access(Guid userId)
    {
        var (db, _) = fixture.Create(_tenant);
        await using (db)
        {
            var tenant = new TenantContext();
            tenant.Begin(_tenant);
            return await new PermissionService(db, tenant, new FakeUser { UserId = userId }, _cache).GetAccessAsync();
        }
    }

    private async Task<(Guid UserId, Guid MembershipId)> SeedMember(params string[] permissions)
    {
        var userId = await NewUser();
        await using var db = fixture.Create(_tenant).Db;

        if (!db.Set<ActivityModule>().Any(m => m.ModuleCode == ModuleCodes.Sales))
        {
            db.Add(ActivityModule.Enabled(ModuleCodes.Sales, ModuleSource.System));
        }

        var membership = ActivityMembership.Member(userId, BranchScope.All);
        db.Add(membership);
        var role = Role.CreateCustom($"R-{membership.Id.ToString("N")[..12]}", "Test", null, null);
        foreach (var permission in permissions)
        {
            role.Grant(permission);
        }

        db.Add(role);
        await db.SaveChangesAsync();

        membership.AssignRole(role.Id, fixture.Clock.UtcNow.UtcDateTime, fixture.User.UserId);
        await db.SaveChangesAsync();
        return (userId, membership.Id);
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
