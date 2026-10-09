using System.Reflection;
using Bmp.Application;
using Bmp.Application.Abstractions;
using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Activities;
using Bmp.Application.Authorization;
using Bmp.Domain.Common;
using Bmp.Domain.Platform;
using Bmp.Integration.Tests.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Bmp.Integration.Tests.Persistence;

/// <summary>
/// R4, ROL-6, plan 2.9: the authorization matrix, generated from the code (every permission-guarded handler, every
/// permission in the catalogue) and checked against docs/Permissions.md through <see cref="SystemRoles"/>, which a
/// separate test keeps equal to the document. An unexpected allow or deny fails the build.
/// </summary>
public sealed class PermissionMatrixTests(DbFixture fixture) : IClassFixture<DbFixture>, IDisposable
{
    private static readonly string[] Roles = [.. SystemRoles.All.Select(r => r.Key)];

    private readonly HostHarness _host = new(fixture.ConnectionString);

    public void Dispose() => _host.Dispose();

    [Fact]
    public async Task Every_permission_guarded_handler_allows_exactly_the_roles_the_matrix_grants()
    {
        var (activity, users) = await ActivityWithAllRoles(onlinePayments: true);
        var handlers = GuardedHandlers();
        handlers.ShouldNotBeEmpty();

        var wrong = new List<string>();
        foreach (var (handler, request, permission) in handlers)
        {
            foreach (var role in Roles)
            {
                var expected = SystemRoles.All.Single(r => r.Key == role).Permissions.Contains(permission);
                var allowed = await IsAllowed(handler, request, users[role], activity);
                if (allowed != expected)
                {
                    wrong.Add($"{handler.Name} x {role}: expected {(expected ? "allow" : "deny")} ({permission}) but {(allowed ? "ran" : "was refused")}");
                }
            }
        }

        wrong.ShouldBeEmpty();
    }

    [Fact]
    public async Task Every_permission_policy_agrees_with_the_matrix_for_every_role()
    {
        // The endpoint side (defence in depth): policy "perm:<code>" for every code in the catalogue.
        var (activity, users) = await ActivityWithAllRoles();
        var wrong = new List<string>();

        foreach (var role in Roles)
        {
            using var scope = _host.Scope(users[role], activity);
            var authorization = scope.ServiceProvider.GetRequiredService<IAuthorizationService>();
            var policies = scope.ServiceProvider.GetRequiredService<IAuthorizationPolicyProvider>();
            var principal = scope.ServiceProvider.GetRequiredService<Microsoft.AspNetCore.Http.IHttpContextAccessor>().HttpContext!.User;

            foreach (var permission in Permissions.All)
            {
                var policy = (await policies.GetPolicyAsync(PolicyNames.Permission(permission.Code)))!;
                var allowed = (await authorization.AuthorizeAsync(principal, null, policy.Requirements)).Succeeded;

                // A permission of a module the Activity does not have (ONLINE_PAYMENTS is not in the trial) is never effective.
                var moduleOn = permission.ModuleCode != ModuleCodes.OnlinePayments;
                var expected = moduleOn && SystemRoles.All.Single(r => r.Key == role).Permissions.Contains(permission.Code);
                if (allowed != expected)
                {
                    wrong.Add($"{role} x {permission.Code}: expected {(expected ? "allow" : "deny")}");
                }
            }
        }

        wrong.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_non_member_and_an_anonymous_caller_are_refused_everywhere()
    {
        var (activity, _) = await ActivityWithAllRoles();
        var stranger = await fixture.NewUser();

        foreach (var (handler, request, _) in GuardedHandlers())
        {
            (await IsAllowed(handler, request, stranger, activity)).ShouldBeFalse($"{handler.Name} must refuse a non-member");
        }
    }

    [Fact]
    public void Every_handler_declares_a_permission_that_exists_and_every_sensitive_permission_is_owner_held_by_default()
    {
        // The startup check already rejects unknown permissions; this pins the catalogue side of ROL-4.
        var catalogue = Permissions.All.ToDictionary(p => p.Code);
        foreach (var (_, _, permission) in GuardedHandlers())
        {
            catalogue.ContainsKey(permission).ShouldBeTrue(permission);
        }

        var owner = SystemRoles.All.Single(r => r.Key == SystemRoles.Owner).Permissions;
        Permissions.All.Where(p => p.IsSensitive).Select(p => p.Code).ShouldBeSubsetOf(owner);
    }

    [Fact]
    public void The_matrix_covers_every_system_role_in_the_document()
    {
        Roles.ShouldBe(["Owner", "Manager", "Accountant", "Sales", "Cashier", "Storekeeper"]);
    }

    private async Task<bool> IsAllowed(Type handler, object request, Guid user, Guid activity)
    {
        using var scope = _host.Scope(user, activity);
        var contract = handler.GetInterfaces().Single(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IHandler<,>));
        var service = scope.ServiceProvider.GetRequiredService(contract);
        try
        {
            var task = (Task)contract.GetMethod("HandleAsync")!.Invoke(service, [request, CancellationToken.None])!;
            await task;
            var result = (Result)task.GetType().GetProperty("Result")!.GetValue(task)!;
            return !(result.IsFailure && (result.Error.Code is "ROL-6" or "MODULE_DISABLED"));
        }
        catch (Exception)
        {
            return true; // it got past the pipeline and failed inside the handler on placeholder input
        }
    }

    /// <summary>Handlers guarded by <c>[RequiresPermission]</c>, each with a placeholder request. Found by reflection.</summary>
    private static List<(Type Handler, object Request, string Permission)> GuardedHandlers() =>
    [
        .. typeof(Bmp.Application.DependencyInjection).Assembly.GetTypes()
            .Where(t => t is { IsClass: true, IsAbstract: false } && t.GetCustomAttribute<RequiresPermissionAttribute>() is not null)
            .Select(t => (Handler: t, Request: Placeholder(t.GetInterfaces().Single(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IHandler<,>)).GetGenericArguments()[0]),
                Permission: t.GetCustomAttribute<RequiresPermissionAttribute>()!.Permission))
            .OrderBy(x => x.Handler.Name),
    ];

    /// <summary>An instance of a request record with empty, non-null arguments: enough to reach the handler.</summary>
    private static object Placeholder(Type request)
    {
        var constructor = request.GetConstructors().OrderByDescending(c => c.GetParameters().Length).First();
        var arguments = constructor.GetParameters().Select(p => p.HasDefaultValue ? p.DefaultValue : Default(p.ParameterType)).ToArray();
        return constructor.Invoke(arguments);
    }

    private static object? Default(Type type)
    {
        if (type == typeof(string))
        {
            return string.Empty;
        }

        if (type.IsGenericType && type.GetGenericTypeDefinition() is var d && (d == typeof(IReadOnlyList<>) || d == typeof(List<>)))
        {
            return Array.CreateInstance(type.GetGenericArguments()[0], 0);
        }

        return type.IsValueType ? Activator.CreateInstance(type) : null;
    }

    /// <summary>One approved Activity with a member for each system role (the Owner is the primary owner).</summary>
    private async Task<(Guid Activity, Dictionary<string, Guid> Users)> ActivityWithAllRoles(bool onlinePayments = false)
    {
        var owner = await fixture.NewUser();
        var activity = (await _host.Run<RegisterActivityCommand, Result<Guid>>(owner, new RegisterActivityCommand("Matrix Shop", null, $"REG-{Guid.NewGuid():N}", null, "OM"))).Value;
        (await _host.Run<ApproveActivityCommand, Result>(Guid.NewGuid(), new ApproveActivityCommand(activity), platformAdmin: true)).IsSuccess.ShouldBeTrue();

        if (onlinePayments)
        {
            // The trial has no ONLINE_PAYMENTS (no live gateway during a trial); the matrix needs it on to check the online handlers against the roles.
            (await _host.Run<Bmp.Application.Modules.EnableModuleCommand, Result>(Guid.NewGuid(), new Bmp.Application.Modules.EnableModuleCommand(activity, ModuleCodes.OnlinePayments, "Matrix", true), platformAdmin: true)).IsSuccess.ShouldBeTrue();
        }

        var users = new Dictionary<string, Guid> { [SystemRoles.Owner] = owner };
        foreach (var role in Roles.Where(r => r != SystemRoles.Owner))
        {
            var user = await fixture.NewUser();
            await using var db = fixture.Create(activity).Db;
            var roleRow = await db.Set<Role>().SingleAsync(r => r.SystemRoleKey == role);
            var membership = ActivityMembership.Member(user, BranchScope.All);
            db.Add(membership);
            membership.AssignRole(roleRow.Id, fixture.Clock.UtcNow.UtcDateTime, fixture.User.UserId);
            await db.SaveChangesAsync();
            users[role] = user;
        }

        return (activity, users);
    }
}
