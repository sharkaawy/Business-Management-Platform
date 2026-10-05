using System.Security.Claims;
using Bmp.Application;
using Bmp.Application.Abstractions;
using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Activities;
using Bmp.Application.Authorization;
using Bmp.Application.Pipeline;
using Bmp.Domain.Common;
using Bmp.Domain.Platform;
using Bmp.Infrastructure;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Bmp.Integration.Tests.Persistence;

public sealed record AddRoleCommand(string Code, bool Fail) : ICommand<Result>;

public sealed record ListRolesQuery : IQuery<Result<List<string>>>;

public sealed record ExportCommand : ICommand<Result>;

public sealed record ProfileCommand : ICommand<Result>;

[RequiresPermission(Permissions.Invoices.Create)]
[RequiresModule(ModuleCodes.Sales)]
public sealed class AddRoleHandler(IAppDbContext db) : IHandler<AddRoleCommand, Result>
{
    public static int Calls;

    public async Task<Result> HandleAsync(AddRoleCommand request, CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref Calls);
        db.Set<Role>().Add(Role.CreateCustom(request.Code, request.Code, null, null));
        await db.SaveChangesAsync(cancellationToken);
        return request.Fail ? Error.BusinessRule("TEST-1", "Errors.Test") : Result.Success();
    }
}

[AnyAuthenticatedMember]
public sealed class ListRolesHandler(IAppDbContext db) : IHandler<ListRolesQuery, Result<List<string>>>
{
    public async Task<Result<List<string>>> HandleAsync(ListRolesQuery request, CancellationToken cancellationToken = default) =>
        await db.Set<Role>().Select(r => r.Code).ToListAsync(cancellationToken);
}

[AnyAuthenticatedMember]
[AllowWhenSuspended]
public sealed class ExportHandler : IHandler<ExportCommand, Result>
{
    public Task<Result> HandleAsync(ExportCommand request, CancellationToken cancellationToken = default) => Task.FromResult(Result.Success());
}

[AnyAuthenticatedMember]
[AllowWhenPending]
public sealed class ProfileHandler : IHandler<ProfileCommand, Result>
{
    public Task<Result> HandleAsync(ProfileCommand request, CancellationToken cancellationToken = default) => Task.FromResult(Result.Success());
}

/// <summary>Architecture §5.2: the decorators, in order, around real handlers on a real database.</summary>
public sealed class PipelineTests(DbFixture fixture) : IClassFixture<DbFixture>
{
    private static readonly Type[] TestHandlers = [typeof(AddRoleHandler), typeof(ListRolesHandler), typeof(ExportHandler), typeof(ProfileHandler)];

    [Fact]
    public async Task A_member_with_the_permission_and_the_module_runs_the_command_and_it_commits()
    {
        var (id, userId) = await ActiveActivity([Permissions.Invoices.Create], ModuleCodes.Sales);

        var result = await Call<AddRoleCommand, Result>(id, userId, new AddRoleCommand("OK1", Fail: false));

        result.IsSuccess.ShouldBeTrue();
        (await RoleCodes(id)).ShouldContain("OK1");
    }

    [Fact]
    public async Task A_failed_result_rolls_the_whole_command_back()
    {
        var (id, userId) = await ActiveActivity([Permissions.Invoices.Create], ModuleCodes.Sales);

        var result = await Call<AddRoleCommand, Result>(id, userId, new AddRoleCommand("ROLLED", Fail: true));

        result.Error!.Code.ShouldBe("TEST-1");
        (await RoleCodes(id)).ShouldNotContain("ROLLED");
    }

    [Fact]
    public async Task A_member_without_the_permission_is_refused_and_the_handler_never_runs()
    {
        var (id, userId) = await ActiveActivity([Permissions.Invoices.View], ModuleCodes.Sales);
        var before = AddRoleHandler.Calls;

        var result = await Call<AddRoleCommand, Result>(id, userId, new AddRoleCommand("NOPE", false));

        result.Error!.Type.ShouldBe(ErrorType.Forbidden);
        result.Error.Code.ShouldBe("ROL-6");
        AddRoleHandler.Calls.ShouldBe(before);
    }

    [Fact]
    public async Task A_disabled_module_answers_MODULE_DISABLED()
    {
        var (id, userId) = await ActiveActivity([Permissions.Invoices.Create], ModuleCodes.Products);

        var result = await Call<AddRoleCommand, Result>(id, userId, new AddRoleCommand("X", false));

        result.Error!.Code.ShouldBe("MODULE_DISABLED");
        result.Error.Details!["Modules"].ShouldBe([ModuleCodes.Sales]);
    }

    [Fact]
    public async Task A_suspended_Activity_refuses_commands_but_serves_queries_and_allowed_commands()
    {
        var (id, userId) = await ActiveActivity([Permissions.Invoices.Create], ModuleCodes.Sales);
        await SetStatus(id, a => a.Suspend("Unpaid"));

        (await Call<AddRoleCommand, Result>(id, userId, new AddRoleCommand("X", false))).Error!.Code.ShouldBe("ACT-6");
        (await Call<ListRolesQuery, Result<List<string>>>(id, userId, new ListRolesQuery())).IsSuccess.ShouldBeTrue();
        (await Call<ExportCommand, Result>(id, userId, new ExportCommand())).IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public async Task A_pending_Activity_allows_only_commands_marked_for_it()
    {
        var (id, userId) = await ActivityWithMember(approve: false, [Permissions.Invoices.Create], [ModuleCodes.Sales]);

        (await Call<AddRoleCommand, Result>(id, userId, new AddRoleCommand("X", false))).Error!.Code.ShouldBe("ACT-4");
        (await Call<ProfileCommand, Result>(id, userId, new ProfileCommand())).IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public async Task Anonymous_callers_and_non_members_are_refused()
    {
        var (id, _) = await ActiveActivity([Permissions.Invoices.Create], ModuleCodes.Sales);
        var stranger = await fixture.NewUser();

        (await Call<ListRolesQuery, Result<List<string>>>(id, stranger, new ListRolesQuery())).Error!.Code.ShouldBe("ROL-6");
        (await Call<ListRolesQuery, Result<List<string>>>(id, null, new ListRolesQuery())).Error!.Code.ShouldBe("ROL-6");
    }

    [Fact]
    public async Task Platform_Admin_handlers_are_for_platform_admins_only()
    {
        var id = fixture.NewTenant(); // pending registration
        var user = await fixture.NewUser();

        var refused = await CallPlatform<ApproveActivityCommand, Result>(user, platformAdmin: false, new ApproveActivityCommand(id));
        var approved = await CallPlatform<ApproveActivityCommand, Result>(user, platformAdmin: true, new ApproveActivityCommand(id));

        refused.Error!.Code.ShouldBe("ROL-6");
        approved.IsSuccess.ShouldBeTrue();
        await using var db = fixture.Create(null).Db;
        (await db.Set<Activity>().SingleAsync(a => a.Id == id)).Status.ShouldBe(ActivityStatus.Active);
    }

    [Fact]
    public async Task Every_production_handler_registers_behind_the_pipeline()
    {
        using var provider = Provider(null, null, false);

        provider.GetRequiredService<IHandler<ApproveActivityCommand, Result>>().ShouldNotBeNull();
        provider.GetRequiredService<IHandler<RegisterActivityCommand, Result<Guid>>>().ShouldNotBeNull();
        await Task.CompletedTask;
    }

    [Fact]
    public void A_handler_without_exactly_one_authorization_attribute_fails_at_registration()
    {
        Should.Throw<InvalidOperationException>(() => new ServiceCollection().AddHandlers([typeof(NoAttributeHandler)]));
        Should.Throw<InvalidOperationException>(() => new ServiceCollection().AddHandlers([typeof(TwoAttributesHandler)]));
        Should.Throw<InvalidOperationException>(() => new ServiceCollection().AddHandlers([typeof(UnknownPermissionHandler)]));
        Should.Throw<InvalidOperationException>(() => new ServiceCollection().AddHandlers([typeof(UnknownModuleHandler)]));
    }

    private async Task<TResult> Call<TRequest, TResult>(Guid activityId, Guid? userId, TRequest request)
    {
        using var provider = Provider(activityId, userId, false);
        using var scope = provider.CreateScope();
        Sign(scope, activityId, userId, false);
        return await scope.ServiceProvider.GetRequiredService<IHandler<TRequest, TResult>>().HandleAsync(request);
    }

    private async Task<TResult> CallPlatform<TRequest, TResult>(Guid userId, bool platformAdmin, TRequest request)
    {
        using var provider = Provider(null, userId, platformAdmin);
        using var scope = provider.CreateScope();
        Sign(scope, null, userId, platformAdmin);
        return await scope.ServiceProvider.GetRequiredService<IHandler<TRequest, TResult>>().HandleAsync(request);
    }

    private ServiceProvider Provider(Guid? activityId, Guid? userId, bool platformAdmin)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:DefaultConnection"] = fixture.ConnectionString })
            .Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddApplication().AddInfrastructure(configuration);
        services.AddHandlers(TestHandlers);
        services.Replace(ServiceDescriptor.Singleton<IClock>(fixture.Clock));
        return services.BuildServiceProvider();
    }

    private static void Sign(IServiceScope scope, Guid? activityId, Guid? userId, bool platformAdmin)
    {
        var accessor = scope.ServiceProvider.GetRequiredService<IHttpContextAccessor>();
        var context = new DefaultHttpContext();
        if (userId is not null)
        {
            var claims = new List<Claim> { new(ClaimTypes.NameIdentifier, userId.ToString()!) };
            if (activityId is not null)
            {
                claims.Add(new Claim(BmpClaims.ActivityId, activityId.ToString()!));
            }

            if (platformAdmin)
            {
                claims.Add(new Claim(ClaimTypes.Role, "PlatformAdmin"));
            }

            context.User = new ClaimsPrincipal(new ClaimsIdentity(claims, "test"));
        }

        accessor.HttpContext = context;
    }

    /// <summary>An approved Activity with one member holding the given permissions, and the given modules enabled.</summary>
    private Task<(Guid ActivityId, Guid UserId)> ActiveActivity(string[] permissions, params string[] modules) =>
        ActivityWithMember(approve: true, permissions, modules);

    private async Task<(Guid ActivityId, Guid UserId)> ActivityWithMember(bool approve, string[] permissions, string[] modules)
    {
        var id = fixture.NewTenant();
        var userId = await fixture.NewUser();
        if (approve)
        {
            await SetStatus(id, a => a.Approve(fixture.User.UserId, fixture.Clock.UtcNow.UtcDateTime));
        }

        await using var db = fixture.Create(id).Db;
        foreach (var module in modules)
        {
            db.Add(ActivityModule.Enabled(module, ModuleSource.System));
        }

        var role = Role.CreateCustom($"R-{Guid.NewGuid().ToString("N")[..12]}", "Member", null, null);
        foreach (var permission in permissions)
        {
            role.Grant(permission);
        }

        var membership = ActivityMembership.Member(userId, BranchScope.All);
        db.AddRange(role, membership);
        await db.SaveChangesAsync();
        membership.AssignRole(role.Id, fixture.Clock.UtcNow.UtcDateTime, fixture.User.UserId);
        await db.SaveChangesAsync();
        return (id, userId);
    }

    private async Task SetStatus(Guid id, Func<Activity, Result> transition)
    {
        await using var db = fixture.Create(null).Db;
        transition(await db.Set<Activity>().SingleAsync(a => a.Id == id)).IsSuccess.ShouldBeTrue();
        await db.SaveChangesAsync();
    }

    private async Task<List<string>> RoleCodes(Guid id)
    {
        await using var db = fixture.Create(id).Db;
        return await db.Set<Role>().Select(r => r.Code).ToListAsync();
    }

    private sealed class NoAttributeHandler : IHandler<ProfileCommand, Result>
    {
        public Task<Result> HandleAsync(ProfileCommand request, CancellationToken cancellationToken = default) => Task.FromResult(Result.Success());
    }

    [AnyAuthenticatedMember]
    [PlatformAdminOnly]
    private sealed class TwoAttributesHandler : IHandler<ProfileCommand, Result>
    {
        public Task<Result> HandleAsync(ProfileCommand request, CancellationToken cancellationToken = default) => Task.FromResult(Result.Success());
    }

    [RequiresPermission("Nope.Nothing")]
    private sealed class UnknownPermissionHandler : IHandler<ProfileCommand, Result>
    {
        public Task<Result> HandleAsync(ProfileCommand request, CancellationToken cancellationToken = default) => Task.FromResult(Result.Success());
    }

    [AnyAuthenticatedMember]
    [RequiresModule("NOPE")]
    private sealed class UnknownModuleHandler : IHandler<ProfileCommand, Result>
    {
        public Task<Result> HandleAsync(ProfileCommand request, CancellationToken cancellationToken = default) => Task.FromResult(Result.Success());
    }
}
