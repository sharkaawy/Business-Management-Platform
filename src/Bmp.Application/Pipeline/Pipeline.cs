using System.Reflection;
using Bmp.Application.Abstractions;
using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Authorization;
using Bmp.Domain.Common;
using Bmp.Domain.Platform;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Bmp.Application.Pipeline;

/// <summary>What a handler declares through its attributes; read once at registration.</summary>
internal sealed record HandlerMetadata(
    Type HandlerType,
    string? Permission,
    bool PlatformAdminOnly,
    bool AuthenticatedUser,
    bool AnyMember,
    IReadOnlyList<string> Modules,
    bool AllowWhenSuspended,
    bool AllowWhenPending)
{
    /// <summary>A handler's authorization attribute count is the startup check: exactly one (ROL-6, R4).</summary>
    public static HandlerMetadata From(Type handlerType)
    {
        var permission = handlerType.GetCustomAttribute<RequiresPermissionAttribute>()?.Permission;
        var meta = new HandlerMetadata(
            handlerType,
            permission,
            handlerType.IsDefined(typeof(PlatformAdminOnlyAttribute), inherit: false),
            handlerType.IsDefined(typeof(AuthenticatedUserAttribute), inherit: false),
            handlerType.IsDefined(typeof(AnyAuthenticatedMemberAttribute), inherit: false),
            [.. handlerType.GetCustomAttributes<RequiresModuleAttribute>().Select(a => a.Module)],
            handlerType.IsDefined(typeof(AllowWhenSuspendedAttribute), inherit: false),
            handlerType.IsDefined(typeof(AllowWhenPendingAttribute), inherit: false));

        var markers = (permission is null ? 0 : 1) + (meta.PlatformAdminOnly ? 1 : 0) + (meta.AuthenticatedUser ? 1 : 0) + (meta.AnyMember ? 1 : 0);
        if (markers != 1)
        {
            throw new InvalidOperationException(
                $"{handlerType.FullName} must declare exactly one of [RequiresPermission], [AnyAuthenticatedMember], [PlatformAdminOnly] or [AuthenticatedUser] (found {markers}).");
        }

        foreach (var module in meta.Modules)
        {
            if (!Bmp.Application.Modules.ModuleGraph.Exists(module))
            {
                throw new InvalidOperationException($"{handlerType.FullName} requires unknown module '{module}'.");
            }
        }

        if (permission is not null && !Permissions.All.Any(p => p.Code == permission))
        {
            throw new InvalidOperationException($"{handlerType.FullName} requires unknown permission '{permission}'.");
        }

        return meta;
    }

    /// <summary>Handlers that run inside an Activity (member handlers); the others run without a tenant.</summary>
    public bool NeedsActivity => Permission is not null || AnyMember;
}

internal static class FailureFactory<TResult>
    where TResult : Result
{
    private static readonly Func<Error, TResult> Create = Build();

    public static TResult From(Error error) => Create(error);

    private static Func<Error, TResult> Build()
    {
        if (typeof(TResult) == typeof(Result))
        {
            return e => (TResult)(object)Result.Failure(e);
        }

        var op = typeof(TResult).GetMethod("op_Implicit", BindingFlags.Public | BindingFlags.Static, [typeof(Error)])
            ?? throw new InvalidOperationException($"{typeof(TResult).Name} cannot be created from an Error.");
        return e => (TResult)op.Invoke(null, [e])!;
    }
}

internal static class RequestKind
{
    public static bool IsCommand(Type request) =>
        request.GetInterfaces().Any(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(ICommand<>));
}

/// <summary>ACT-4, ACT-6, ACT-9: a command runs only while the Activity's state allows it (Architecture §5.2, decorator 2).</summary>
internal sealed class ActivityStateDecorator<TRequest, TResult>(
    IHandler<TRequest, TResult> inner, HandlerMetadata meta, IAppDbContext db, ITenantContext tenant)
    : IHandler<TRequest, TResult>
    where TResult : Result
{
    private static readonly bool IsCommand = RequestKind.IsCommand(typeof(TRequest));

    public async Task<TResult> HandleAsync(TRequest request, CancellationToken cancellationToken = default)
    {
        if (IsCommand && meta.NeedsActivity && tenant.HasTenant && !tenant.IsPlatformOperation)
        {
            var activityId = tenant.ActivityId;
            var status = await db.Set<Activity>().Where(a => a.Id == activityId).Select(a => (ActivityStatus?)a.Status).FirstOrDefaultAsync(cancellationToken);
            var error = status switch
            {
                ActivityStatus.Active => null,
                ActivityStatus.PendingApproval when meta.AllowWhenPending => null,
                ActivityStatus.PendingApproval => Error.Forbidden("ACT-4", "Errors.Activities.PendingApproval"),
                ActivityStatus.Suspended when meta.AllowWhenSuspended => null,
                ActivityStatus.Suspended => Error.Forbidden("ACT-6", "Errors.Activities.ReadOnly"),
                null => Error.NotFound("ACT-4", "Errors.Activities.NotFound"),
                _ => Error.Forbidden("ACT-9", "Errors.Activities.NotAvailable"),
            };

            if (error is not null)
            {
                return FailureFactory<TResult>.From(error);
            }
        }

        return await inner.HandleAsync(request, cancellationToken);
    }
}

/// <summary>ROL-2, PLN-6, M-3: a disabled module answers <c>MODULE_DISABLED</c> (decorator 3).</summary>
internal sealed class ModuleGateDecorator<TRequest, TResult>(
    IHandler<TRequest, TResult> inner, HandlerMetadata meta, IPermissionService permissions, ITenantContext tenant)
    : IHandler<TRequest, TResult>
    where TResult : Result
{
    public async Task<TResult> HandleAsync(TRequest request, CancellationToken cancellationToken = default)
    {
        if (meta.Modules.Count > 0)
        {
            var access = tenant.HasTenant ? await permissions.GetAccessAsync(cancellationToken) : null;
            if (access is null)
            {
                return FailureFactory<TResult>.From(Error.Forbidden("ROL-6", "Errors.Forbidden"));
            }

            var disabled = meta.Modules.Where(m => !access.HasModule(m)).ToList();
            if (disabled.Count > 0)
            {
                return FailureFactory<TResult>.From(new Error(
                    "MODULE_DISABLED", "Errors.Modules.Disabled", ErrorType.Forbidden, new Dictionary<string, string[]> { ["Modules"] = [.. disabled] }));
            }
        }

        return await inner.HandleAsync(request, cancellationToken);
    }
}

/// <summary>ROL-6, R4: who may call the handler, from the attribute it declares (decorator 4).</summary>
internal sealed class AuthorizationDecorator<TRequest, TResult>(
    IHandler<TRequest, TResult> inner,
    HandlerMetadata meta,
    IPermissionService permissions,
    ITenantContext tenant,
    ICurrentUser user,
    IAuditWriter audit,
    IUnitOfWork unitOfWork,
    ITenantScope scope)
    : IHandler<TRequest, TResult>
    where TResult : Result
{
    public async Task<TResult> HandleAsync(TRequest request, CancellationToken cancellationToken = default)
    {
        var (allowed, access) = await IsAllowedAsync(cancellationToken);
        if (!allowed)
        {
            await AuditDeniedAsync(cancellationToken);
            return FailureFactory<TResult>.From(Error.Forbidden("ROL-6", "Errors.Forbidden"));
        }

        // BRN-4: from here on, branch-scoped documents are filtered to the member's branches. Fails closed for a member with none assigned.
        if (access is not null)
        {
            scope.RestrictBranches(access.BranchIds);
        }

        return await inner.HandleAsync(request, cancellationToken);
    }

    /// <summary>Rules §13.1 (Security): a signed-in member refused on a sensitive permission leaves a trace (ROL-4).</summary>
    private async Task AuditDeniedAsync(CancellationToken cancellationToken)
    {
        if (meta.Permission is null || !user.IsAuthenticated || !tenant.HasTenant
            || !Permissions.All.Any(p => p.Code == meta.Permission && p.IsSensitive))
        {
            return;
        }

        audit.Record("Security.PermissionDenied", meta.HandlerType.Name, reason: meta.Permission);
        await unitOfWork.SaveChangesAsync(cancellationToken);
    }

    private async Task<(bool Allowed, MemberAccess? Access)> IsAllowedAsync(CancellationToken cancellationToken)
    {
        if (!user.IsAuthenticated)
        {
            return (false, null);
        }

        if (meta.PlatformAdminOnly)
        {
            return (user.IsPlatformAdmin, null);
        }

        if (meta.AuthenticatedUser)
        {
            return (true, null);
        }

        if (!tenant.HasTenant)
        {
            return (false, null);
        }

        var access = await permissions.GetAccessAsync(cancellationToken);
        var allowed = access is not null && (meta.Permission is null || access.Has(meta.Permission));
        return (allowed, allowed ? access : null);
    }
}

/// <summary>AR-25: one command, one transaction; a failed result rolls it back (decorator 6).</summary>
internal sealed class TransactionDecorator<TRequest, TResult>(IHandler<TRequest, TResult> inner, ITransactionRunner runner)
    : IHandler<TRequest, TResult>
    where TResult : Result
{
    private static readonly bool IsCommand = RequestKind.IsCommand(typeof(TRequest));

    public Task<TResult> HandleAsync(TRequest request, CancellationToken cancellationToken = default) =>
        IsCommand
            ? runner.RunAsync(ct => inner.HandleAsync(request, ct), result => result.IsSuccess, cancellationToken)
            : inner.HandleAsync(request, cancellationToken);
}

public static class HandlerRegistration
{
    /// <summary>
    /// Registers every <c>IHandler&lt;,&gt;</c> in the assembly behind the pipeline. Fails at startup, not at first use,
    /// when a handler declares no authorization attribute or an unknown permission or module.
    /// </summary>
    public static IServiceCollection AddHandlers(this IServiceCollection services, Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        return services.AddHandlers(assembly.GetTypes());
    }

    /// <summary>Same registration for an explicit list of types (the pipeline tests register their own handlers).</summary>
    public static IServiceCollection AddHandlers(this IServiceCollection services, IEnumerable<Type> types)
    {
        ArgumentNullException.ThrowIfNull(types);

        foreach (var type in types.Where(t => t is { IsClass: true, IsAbstract: false, IsGenericTypeDefinition: false }))
        {
            var contracts = type.GetInterfaces().Where(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IHandler<,>)).ToList();
            if (contracts.Count == 0)
            {
                continue;
            }

            var meta = HandlerMetadata.From(type);
            services.AddScoped(type);
            foreach (var contract in contracts)
            {
                var args = contract.GetGenericArguments();
                services.AddScoped(contract, sp => Decorate(sp, type, args, meta));
            }
        }

        return services;
    }

    private static object Decorate(IServiceProvider sp, Type handlerType, Type[] args, HandlerMetadata meta)
    {
        object current = sp.GetRequiredService(handlerType);

        // Innermost first: transaction, authorization, module gate, state gate (outermost).
        foreach (var decorator in new[] { typeof(TransactionDecorator<,>), typeof(AuthorizationDecorator<,>), typeof(ModuleGateDecorator<,>), typeof(ActivityStateDecorator<,>) })
        {
            var closed = decorator.MakeGenericType(args);
            current = decorator == typeof(TransactionDecorator<,>)
                ? ActivatorUtilities.CreateInstance(sp, closed, current)
                : ActivatorUtilities.CreateInstance(sp, closed, current, meta);
        }

        return current;
    }
}
