using System.Security.Claims;
using Bmp.Application.Abstractions;
using Bmp.Infrastructure.Tenancy;
using Microsoft.AspNetCore.Http;

namespace Bmp.Integration.Tests.Persistence;

/// <summary>The tenant comes from claims only (ISO-2, AR-20, R3).</summary>
public sealed class TenantContextTests
{
    [Fact]
    public void Activity_is_read_from_the_claim()
    {
        var id = Guid.NewGuid();
        var context = new TenantContext(Accessor(new Claim(BmpClaims.ActivityId, id.ToString())));

        context.HasTenant.ShouldBeTrue();
        context.ActivityId.ShouldBe(id);
    }

    [Fact]
    public void Request_values_never_set_the_tenant()
    {
        var http = new DefaultHttpContext();
        http.Request.Headers["X-Activity-Id"] = Guid.NewGuid().ToString();
        http.Request.QueryString = new QueryString($"?activityId={Guid.NewGuid()}");
        var context = new TenantContext(new HttpContextAccessor { HttpContext = http });

        context.HasTenant.ShouldBeFalse();
        Should.Throw<TenantContextMissingException>(() => context.ActivityId);
    }

    [Theory]
    [InlineData("not-a-guid")]
    [InlineData("00000000-0000-0000-0000-000000000000")]
    public void Malformed_claim_fails_closed(string value)
    {
        var context = new TenantContext(Accessor(new Claim(BmpClaims.ActivityId, value)));

        context.HasTenant.ShouldBeFalse();
    }

    [Fact]
    public void An_explicit_scope_takes_precedence_over_the_claim_and_scopes_never_nest()
    {
        var jobs = new TenantContext();
        var id = Guid.NewGuid();
        using (jobs.Begin(id))
        {
            jobs.ActivityId.ShouldBe(id);
        }

        jobs.HasTenant.ShouldBeFalse();

        // A signed-in member can still act on another Activity through server-chosen scopes (register another Activity,
        // accept an invitation, Platform Admin work), and the claim is back when the scope ends.
        var claimed = Guid.NewGuid();
        var other = Guid.NewGuid();
        var request = new TenantContext(Accessor(new Claim(BmpClaims.ActivityId, claimed.ToString())));
        using (request.BeginPlatform(other))
        {
            request.ActivityId.ShouldBe(other);
            request.IsPlatformOperation.ShouldBeTrue();
            Should.Throw<InvalidOperationException>(() => request.Begin(Guid.NewGuid()));
        }

        request.ActivityId.ShouldBe(claimed);
        request.IsPlatformOperation.ShouldBeFalse();
    }

    private static IHttpContextAccessor Accessor(Claim claim) => new HttpContextAccessor
    {
        HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity([claim], "test")) },
    };
}
