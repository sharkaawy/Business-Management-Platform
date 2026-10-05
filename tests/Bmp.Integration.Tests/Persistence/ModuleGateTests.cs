using System.Security.Claims;
using Bmp.Application.Abstractions;
using Bmp.Application.Authorization;
using Bmp.Domain.Platform;
using Bmp.Infrastructure.Authorization;
using Bmp.Infrastructure.Tenancy;
using Bmp.Integration.Tests.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Policy;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;

namespace Bmp.Integration.Tests.Persistence;

/// <summary>ROL-2, PLN-6, M-3: a disabled module answers 403 MODULE_DISABLED and drops out of the navigation.</summary>
public sealed class ModuleGateTests(DbFixture fixture) : IClassFixture<DbFixture>
{
    private static readonly ClaimsPrincipal User = new(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, Guid.NewGuid().ToString())], "test"));

    [Fact]
    public async Task A_permission_of_an_enabled_module_is_granted()
    {
        var result = await Authorize(Access([Permissions.Invoices.View], [ModuleCodes.Sales]), "perm:" + Permissions.Invoices.View);

        result.Succeeded.ShouldBeTrue();
    }

    [Fact]
    public async Task A_permission_missing_only_because_its_module_is_off_fails_with_MODULE_DISABLED()
    {
        var result = await Authorize(Access([], [ModuleCodes.Products]), "perm:" + Permissions.Invoices.View);

        result.Succeeded.ShouldBeFalse();
        result.Failure!.FailureReasons.Select(r => r.Message).ShouldContain("MODULE_DISABLED");
    }

    [Fact]
    public async Task A_permission_the_member_just_lacks_fails_without_the_module_code()
    {
        var result = await Authorize(Access([Permissions.Invoices.View], [ModuleCodes.Sales]), "perm:" + Permissions.Invoices.Create);

        result.Succeeded.ShouldBeFalse();
        result.Failure!.FailureReasons.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_module_guard_passes_only_when_the_module_is_enabled()
    {
        (await Authorize(Access([], [ModuleCodes.Reports]), "module:" + ModuleCodes.Reports)).Succeeded.ShouldBeTrue();

        var off = await Authorize(Access([], [ModuleCodes.Sales]), "module:" + ModuleCodes.Reports);
        off.Succeeded.ShouldBeFalse();
        off.Failure!.FailureReasons.Select(r => r.Message).ShouldContain("MODULE_DISABLED");
    }

    [Fact]
    public async Task A_non_member_is_refused_without_the_module_code()
    {
        var result = await Authorize(null, "perm:" + Permissions.Invoices.View);

        result.Succeeded.ShouldBeFalse();
        result.Failure!.FailureReasons.ShouldBeEmpty();
    }

    [Fact]
    public async Task The_result_handler_writes_403_with_the_MODULE_DISABLED_code()
    {
        var context = new DefaultHttpContext();
        context.Response.Body = new MemoryStream();
        var failure = AuthorizationFailure.Failed([new AuthorizationFailureReason(new PermissionHandler(null!, null!), "MODULE_DISABLED")]);

        await new ModuleDisabledResultHandler().HandleAsync(
            _ => Task.CompletedTask, context, new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build(), PolicyAuthorizationResult.Forbid(failure));

        context.Response.StatusCode.ShouldBe(403);
        context.Response.ContentType.ShouldStartWith("application/problem+json");
        context.Response.Body.Position = 0;
        new StreamReader(context.Response.Body).ReadToEnd().ShouldContain("MODULE_DISABLED");
    }

    [Fact]
    public void Navigation_entries_follow_the_module_and_the_permission()
    {
        var access = Access([Permissions.Invoices.View], [ModuleCodes.Sales]);

        access.IsVisible(ModuleCodes.Sales).ShouldBeTrue();
        access.IsVisible(ModuleCodes.Sales, Permissions.Invoices.View).ShouldBeTrue();
        access.IsVisible(ModuleCodes.Sales, Permissions.Invoices.Create).ShouldBeFalse();
        access.IsVisible(ModuleCodes.Reports).ShouldBeFalse();
    }

    [Fact]
    public async Task Disabling_a_module_in_the_database_turns_the_gate_and_the_navigation_off_on_the_next_request()
    {
        var id = fixture.NewTenant();
        var userId = await fixture.NewUser();
        await using (var platform = fixture.Create(null).Db)
        {
            (await platform.Set<Activity>().SingleAsync(a => a.Id == id)).Approve(fixture.User.UserId, fixture.Clock.UtcNow.UtcDateTime);
            await platform.SaveChangesAsync();
        }

        await using (var db = fixture.Create(id).Db)
        {
            foreach (var module in new[] { ModuleCodes.Products, ModuleCodes.Customers, ModuleCodes.Taxes, ModuleCodes.Sales })
            {
                db.Add(ActivityModule.Enabled(module, ModuleSource.System));
            }

            var role = Role.CreateCustom($"R-{Guid.NewGuid().ToString("N")[..12]}", "Cashier", null, null);
            role.Grant(Permissions.Invoices.View);
            var membership = ActivityMembership.Member(userId, BranchScope.All);
            db.AddRange(role, membership);
            await db.SaveChangesAsync();
            membership.AssignRole(role.Id, fixture.Clock.UtcNow.UtcDateTime, fixture.User.UserId);
            await db.SaveChangesAsync();
        }

        var cache = new MemoryCache(new MemoryCacheOptions());
        (await RealAuthorize(id, userId, cache)).Succeeded.ShouldBeTrue();

        var tenant = new TenantContext();
        var (admin, audit) = fixture.CreateWith(tenant);
        await using (admin)
        {
            var result = await new Bmp.Application.Modules.DisableModuleHandler(admin, tenant, tenant, audit)
                .HandleAsync(new Bmp.Application.Modules.DisableModuleCommand(id, ModuleCodes.Sales, "Customer asked"));
            result.IsSuccess.ShouldBeTrue();
        }

        var after = await RealAuthorize(id, userId, cache);
        after.Succeeded.ShouldBeFalse();
        after.Failure!.FailureReasons.Select(r => r.Message).ShouldContain("MODULE_DISABLED");
    }

    private async Task<AuthorizationResult> RealAuthorize(Guid activityId, Guid userId, IMemoryCache cache)
    {
        var tenant = new TenantContext();
        tenant.Begin(activityId);
        var (db, _) = fixture.CreateWith(tenant);
        await using (db)
        {
            var permissions = new PermissionService(db, tenant, new FakeUser { UserId = userId }, cache);
            return await Run(permissions, tenant, "perm:" + Permissions.Invoices.View);
        }
    }

    private static Task<AuthorizationResult> Authorize(MemberAccess? access, string policy)
    {
        var tenant = new TenantContext();
        tenant.Begin(Guid.NewGuid());
        return Run(new FixedPermissions(access), tenant, policy);
    }

    private static async Task<AuthorizationResult> Run(IPermissionService permissions, TenantContext tenant, string policy)
    {
        var services = new ServiceCollection()
            .AddLogging()
            .AddAuthorization()
            .AddSingleton<IAuthorizationPolicyProvider, PermissionPolicyProvider>()
            .AddSingleton(permissions)
            .AddSingleton<ITenantContext>(tenant)
            .AddSingleton<IAuthorizationHandler, PermissionHandler>()
            .AddSingleton<IAuthorizationHandler, ModuleHandler>()
            .BuildServiceProvider();

        var provider = services.GetRequiredService<IAuthorizationPolicyProvider>();
        var resolved = (await provider.GetPolicyAsync(policy))!;
        return await services.GetRequiredService<IAuthorizationService>().AuthorizeAsync(User, null, resolved.Requirements);
    }

    private static MemberAccess Access(string[] permissions, string[] modules) =>
        new(Guid.NewGuid(), false, 1, permissions.ToHashSet(), modules.ToHashSet());

    private sealed class FixedPermissions(MemberAccess? access) : IPermissionService
    {
        public Task<MemberAccess?> GetAccessAsync(CancellationToken cancellationToken = default) => Task.FromResult(access);
    }
}
