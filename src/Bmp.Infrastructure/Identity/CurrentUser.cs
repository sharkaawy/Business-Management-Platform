using System.Security.Claims;
using Bmp.Application.Abstractions;
using Microsoft.AspNetCore.Http;

namespace Bmp.Infrastructure.Identity;

/// <summary>
/// Reads the signed-in user from the HTTP request. Outside a request (jobs) the actor is the system user.
/// An anonymous request that tries to write attributed data fails instead of writing as "system".
/// Membership, permissions and branch scope arrive in Phase 1.6.
/// </summary>
internal sealed class CurrentUser(IHttpContextAccessor httpContextAccessor) : ICurrentUser
{
    public Guid UserId
    {
        get
        {
            var http = httpContextAccessor.HttpContext;
            if (http is null || http.Items.ContainsKey(Actors.SystemRequestItem))
            {
                return Actors.SystemUserId;
            }

            var value = http.User.FindFirstValue(ClaimTypes.NameIdentifier);
            return Guid.TryParse(value, out var id)
                ? id
                : throw new InvalidOperationException("An anonymous request cannot write attributed data.");
        }
    }

    public bool IsAuthenticated => httpContextAccessor.HttpContext?.User.Identity?.IsAuthenticated == true;

    public bool IsEmailVerified => httpContextAccessor.HttpContext?.User.FindFirstValue(BmpClaims.EmailVerified) == "true";

    public bool IsPlatformAdmin => httpContextAccessor.HttpContext?.User.IsInRole(IdentityRoles.PlatformAdmin) == true;

    public string? Email => httpContextAccessor.HttpContext?.User.FindFirstValue(ClaimTypes.Email);

    public string Actor =>
        httpContextAccessor.HttpContext is null ? "system:jobs" : httpContextAccessor.HttpContext.Items.ContainsKey(Actors.SystemRequestItem) ? "system:webhook" : IsAuthenticated ? $"user:{UserId}" : "anonymous";
}

internal sealed class RequestContext(IHttpContextAccessor httpContextAccessor) : IRequestContext
{
    public string? IpAddress => httpContextAccessor.HttpContext?.Connection.RemoteIpAddress?.ToString();

    public string? UserAgent
    {
        get
        {
            var value = httpContextAccessor.HttpContext?.Request.Headers.UserAgent.ToString();
            return string.IsNullOrEmpty(value) ? null : value[..Math.Min(value.Length, 400)];
        }
    }

    public string? CorrelationId => httpContextAccessor.HttpContext?.TraceIdentifier;
}
