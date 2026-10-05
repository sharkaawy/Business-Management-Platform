using Bmp.Application.Authorization;
using Bmp.Application.Modules;
using Bmp.Domain.Common;
using Bmp.Domain.Platform;
using Bmp.Infrastructure.Authorization;
using Bmp.Infrastructure.Tenancy;
using Bmp.Integration.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace Bmp.Integration.Tests.Persistence;

/// <summary>PLN-2..5, ROL-7, M-1..3: module changes by a Platform Admin.</summary>
public sealed class ModuleChangeTests(DbFixture fixture) : IClassFixture<DbFixture>
{
    private readonly MemoryCache _cache = new(new MemoryCacheOptions());

    [Fact]
    public async Task Enabling_with_missing_dependencies_fails_and_lists_them_when_not_included()
    {
        var (id, _) = await NewActivity(ModuleCodes.Products);

        var result = await Enable(id, ModuleCodes.Sales, includeDependencies: false);

        result.Error!.Code.ShouldBe("PLN-4");
        result.Error.Details!["Modules"].Order().ShouldBe(new[] { ModuleCodes.Customers, ModuleCodes.Taxes }.Order());
        (await Enabled(id)).ShouldNotContain(ModuleCodes.Sales);
    }

    [Fact]
    public async Task Enabling_with_dependencies_included_adds_them_as_admin_overrides_and_bumps_members()
    {
        var (id, userId) = await NewActivity(ModuleCodes.Products);
        var before = await Version(id, userId);

        (await Enable(id, ModuleCodes.Sales, includeDependencies: true)).IsSuccess.ShouldBeTrue();

        new[] { ModuleCodes.Sales, ModuleCodes.Customers, ModuleCodes.Taxes }.ShouldBeSubsetOf(await Enabled(id));
        await using var db = fixture.Create(id).Db;
        var sales = await db.Set<ActivityModule>().SingleAsync(m => m.ModuleCode == ModuleCodes.Sales);
        sales.Source.ShouldBe(ModuleSource.AdminOverride);
        sales.Reason.ShouldBe("Customer asked");
        (await Version(id, userId)).ShouldBe(before + 1);
    }

    [Fact]
    public async Task Enabling_an_enabled_module_changes_nothing()
    {
        var (id, userId) = await NewActivity(ModuleCodes.Products);
        var before = await Version(id, userId);

        (await Enable(id, ModuleCodes.Products, includeDependencies: false)).IsSuccess.ShouldBeTrue();

        (await Version(id, userId)).ShouldBe(before);
    }

    [Fact]
    public async Task Disabling_is_blocked_while_an_enabled_module_depends_on_it()
    {
        var (id, _) = await NewActivity(ModuleCodes.Products, ModuleCodes.Customers, ModuleCodes.Taxes, ModuleCodes.Sales);

        var result = await Disable(id, ModuleCodes.Customers);

        result.Error!.Code.ShouldBe("PLN-4");
        result.Error.Details!["Modules"].ShouldBe([ModuleCodes.Sales]);
        (await Enabled(id)).ShouldContain(ModuleCodes.Customers);

        (await Disable(id, ModuleCodes.Sales)).IsSuccess.ShouldBeTrue();
        (await Disable(id, ModuleCodes.Customers)).IsSuccess.ShouldBeTrue();
        (await Enabled(id)).ShouldNotContain(ModuleCodes.Customers);
    }

    [Fact]
    public async Task Core_modules_cannot_be_disabled()
    {
        var (id, _) = await NewActivity(ModuleCodes.Users);

        var result = await Disable(id, ModuleCodes.Users);

        result.Error!.Code.ShouldBe("PLN-5");
    }

    [Fact]
    public async Task A_reason_is_required_and_the_module_must_exist()
    {
        var (id, _) = await NewActivity(ModuleCodes.Products);

        (await Run(db => new EnableModuleHandler(db.Db, db.Tenant, db.Tenant, db.Audit)
            .HandleAsync(new EnableModuleCommand(id, ModuleCodes.Customers, " ", true)))).Error!.Type.ShouldBe(ErrorType.Validation);
        (await Enable(id, "NOPE", true)).Error!.Type.ShouldBe(ErrorType.Validation);
        (await Enable(Guid.NewGuid(), ModuleCodes.Products, true)).Error!.Type.ShouldBe(ErrorType.NotFound);
    }

    [Fact]
    public async Task Disabling_a_module_removes_its_permissions_from_the_members_effective_set()
    {
        var (id, userId) = await NewActivity(ModuleCodes.Products, ModuleCodes.Customers, ModuleCodes.Taxes, ModuleCodes.Sales);
        (await Access(id, userId)).Has(Permissions.Invoices.View).ShouldBeTrue();

        (await Disable(id, ModuleCodes.Sales)).IsSuccess.ShouldBeTrue();

        var access = await Access(id, userId);
        access.Has(Permissions.Invoices.View).ShouldBeFalse();
        access.Has(Permissions.Products.View).ShouldBeTrue(); // PRODUCTS is still enabled
    }

    [Fact]
    public async Task A_pending_Activity_cannot_have_its_modules_changed()
    {
        var pending = fixture.NewTenant();

        var result = await Enable(pending, ModuleCodes.Products, true);

        result.Error!.Code.ShouldBe("PLN-3");
        result.Error.Type.ShouldBe(ErrorType.BusinessRule);
    }

    private Task<Result> Enable(Guid id, string module, bool includeDependencies) =>
        Run(db => new EnableModuleHandler(db.Db, db.Tenant, db.Tenant, db.Audit)
            .HandleAsync(new EnableModuleCommand(id, module, "Customer asked", includeDependencies)));

    private Task<Result> Disable(Guid id, string module) =>
        Run(db => new DisableModuleHandler(db.Db, db.Tenant, db.Tenant, db.Audit)
            .HandleAsync(new DisableModuleCommand(id, module, "Customer asked")));

    private async Task<Result> Run(Func<Ctx, Task<Result>> action)
    {
        var tenant = new TenantContext();
        var (db, audit) = fixture.CreateWith(tenant);
        await using (db)
        {
            return await action(new Ctx(db, tenant, audit));
        }
    }

    /// <summary>An active Activity with the given modules enabled, and one member holding Invoices.View.</summary>
    private async Task<(Guid ActivityId, Guid UserId)> NewActivity(params string[] modules)
    {
        var id = fixture.NewTenant();
        var userId = await fixture.NewUser();

        await using (var platform = fixture.Create(null).Db)
        {
            (await platform.Set<Activity>().SingleAsync(a => a.Id == id)).Approve(fixture.User.UserId, fixture.Clock.UtcNow.UtcDateTime);
            await platform.SaveChangesAsync();
        }

        await using var db = fixture.Create(id).Db;
        foreach (var module in modules)
        {
            db.Add(ActivityModule.Enabled(module, ModuleSource.System));
        }

        var role = Role.CreateCustom($"R-{Guid.NewGuid().ToString("N")[..12]}", "Member", null, null);
        role.Grant(Permissions.Invoices.View);
        role.Grant(Permissions.Products.View);
        var membership = ActivityMembership.Member(userId, BranchScope.All);
        db.AddRange(role, membership);
        await db.SaveChangesAsync();
        membership.AssignRole(role.Id, fixture.Clock.UtcNow.UtcDateTime, fixture.User.UserId);
        await db.SaveChangesAsync();
        return (id, userId);
    }

    private async Task<List<string>> Enabled(Guid id)
    {
        await using var db = fixture.Create(id).Db;
        return await db.Set<ActivityModule>().Where(m => m.IsEnabled).Select(m => m.ModuleCode).ToListAsync();
    }

    private async Task<int> Version(Guid id, Guid userId)
    {
        await using var db = fixture.Create(id).Db;
        return await db.Set<ActivityMembership>().Where(m => m.UserId == userId).Select(m => m.PermissionVersion).SingleAsync();
    }

    private async Task<Application.Abstractions.MemberAccess> Access(Guid id, Guid userId)
    {
        var tenant = new TenantContext();
        tenant.Begin(id);
        var (db, _) = fixture.CreateWith(tenant);
        await using (db)
        {
            return (await new PermissionService(db, tenant, new FakeUser { UserId = userId }, _cache).GetAccessAsync())!;
        }
    }

    private sealed record Ctx(TestDbContext Db, TenantContext Tenant, Bmp.Infrastructure.Auditing.AuditBuffer Audit);
}
