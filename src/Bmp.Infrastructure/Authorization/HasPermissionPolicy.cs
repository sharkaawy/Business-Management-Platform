using Bmp.Application.Abstractions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Policy;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;

namespace Bmp.Infrastructure.Authorization;

/// <summary>Endpoint guard: <c>[HasPermission(Permissions.Products.View)]</c> (ROL-6).</summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = false)]
public sealed class HasPermissionAttribute(string permission)
    : AuthorizeAttribute(HasPermissionPolicy.Prefix + permission)
{
    public string Permission { get; } = permission;
}

/// <summary>Endpoint guard for a whole area that only needs its module enabled: <c>[RequiresModule(ModuleCodes.Reports)]</c> (M-3).</summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = false)]
public sealed class RequiresModuleAttribute(string module)
    : AuthorizeAttribute(HasPermissionPolicy.ModulePrefix + module)
{
    public string Module { get; } = module;
}

internal static class HasPermissionPolicy
{
    public const string Prefix = "perm:";

    public const string ModulePrefix = "module:";

    /// <summary>The code a client sees in a 403 body when the module is switched off for the Activity (M-3).</summary>
    public const string ModuleDisabledCode = "MODULE_DISABLED";
}

internal sealed class PermissionRequirement(string permission) : IAuthorizationRequirement
{
    public string Permission { get; } = permission;
}

internal sealed class ModuleRequirement(string module) : IAuthorizationRequirement
{
    public string Module { get; } = module;
}

/// <summary>Builds a policy per permission or module code on demand, so no policy list has to be maintained.</summary>
internal sealed class PermissionPolicyProvider(IOptions<AuthorizationOptions> options) : DefaultAuthorizationPolicyProvider(options)
{
    public override async Task<AuthorizationPolicy?> GetPolicyAsync(string policyName)
    {
        if (policyName.StartsWith(HasPermissionPolicy.Prefix, StringComparison.Ordinal))
        {
            return new AuthorizationPolicyBuilder()
                .RequireAuthenticatedUser()
                .AddRequirements(new PermissionRequirement(policyName[HasPermissionPolicy.Prefix.Length..]))
                .Build();
        }

        if (policyName.StartsWith(HasPermissionPolicy.ModulePrefix, StringComparison.Ordinal))
        {
            return new AuthorizationPolicyBuilder()
                .RequireAuthenticatedUser()
                .AddRequirements(new ModuleRequirement(policyName[HasPermissionPolicy.ModulePrefix.Length..]))
                .Build();
        }

        return await base.GetPolicyAsync(policyName);
    }
}

/// <summary>
/// ROL-2, M-3: a permission is checked together with its module. When the member lacks the permission only because
/// the module is disabled, the failure says so, so the client can tell "switched off" from "not allowed".
/// </summary>
internal sealed class PermissionHandler(IPermissionService permissions, ITenantContext tenant)
    : AuthorizationHandler<PermissionRequirement>
{
    protected override async Task HandleRequirementAsync(AuthorizationHandlerContext context, PermissionRequirement requirement)
    {
        if (!tenant.HasTenant)
        {
            return;
        }

        var access = await permissions.GetAccessAsync();
        if (access is null)
        {
            return;
        }

        if (access.Has(requirement.Permission))
        {
            context.Succeed(requirement);
            return;
        }

        var module = Application.Authorization.Permissions.All.FirstOrDefault(p => p.Code == requirement.Permission)?.ModuleCode;
        if (module is not null && !access.HasModule(module))
        {
            context.Fail(new AuthorizationFailureReason(this, HasPermissionPolicy.ModuleDisabledCode));
        }
    }
}

internal sealed class ModuleHandler(IPermissionService permissions, ITenantContext tenant)
    : AuthorizationHandler<ModuleRequirement>
{
    protected override async Task HandleRequirementAsync(AuthorizationHandlerContext context, ModuleRequirement requirement)
    {
        if (!tenant.HasTenant)
        {
            return;
        }

        var access = await permissions.GetAccessAsync();
        if (access is null)
        {
            return;
        }

        if (access.HasModule(requirement.Module))
        {
            context.Succeed(requirement);
        }
        else
        {
            context.Fail(new AuthorizationFailureReason(this, HasPermissionPolicy.ModuleDisabledCode));
        }
    }
}

/// <summary>M-3: <c>403</c> with <c>code = MODULE_DISABLED</c> for a switched-off module; everything else is the default behaviour.</summary>
internal sealed class ModuleDisabledResultHandler : IAuthorizationMiddlewareResultHandler
{
    private readonly AuthorizationMiddlewareResultHandler _default = new();

    public async Task HandleAsync(RequestDelegate next, HttpContext context, AuthorizationPolicy policy, PolicyAuthorizationResult authorizeResult)
    {
        var disabled = authorizeResult.Forbidden
            && authorizeResult.AuthorizationFailure?.FailureReasons.Any(r => r.Message == HasPermissionPolicy.ModuleDisabledCode) == true;

        if (!disabled)
        {
            await _default.HandleAsync(next, context, policy, authorizeResult);
            return;
        }

        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        await context.Response.WriteAsJsonAsync(
            new { code = HasPermissionPolicy.ModuleDisabledCode, status = 403, title = "Errors.Modules.Disabled" },
            options: null,
            contentType: "application/problem+json");
    }
}
