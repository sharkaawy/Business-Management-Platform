using Bmp.Application.Abstractions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;

namespace Bmp.Infrastructure.Authorization;

/// <summary>Endpoint guard: <c>[HasPermission(Permissions.Products.View)]</c> (ROL-6).</summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = false)]
public sealed class HasPermissionAttribute(string permission)
    : AuthorizeAttribute(HasPermissionPolicy.Prefix + permission)
{
    public string Permission { get; } = permission;
}

internal static class HasPermissionPolicy
{
    public const string Prefix = "perm:";
}

internal sealed class PermissionRequirement(string permission) : IAuthorizationRequirement
{
    public string Permission { get; } = permission;
}

/// <summary>Builds a policy per permission code on demand, so no policy list has to be maintained.</summary>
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

        return await base.GetPolicyAsync(policyName);
    }
}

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
        if (access?.Has(requirement.Permission) == true)
        {
            context.Succeed(requirement);
        }
    }
}
