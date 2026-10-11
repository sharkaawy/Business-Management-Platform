using Bmp.Web.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.DependencyInjection;

namespace Bmp.Architecture.Tests;

/// <summary>OWASP A05 for the Web host: the response headers every page carries, and a nonce that is new for every request.</summary>
public sealed class SecurityHeaderTests
{
    private sealed class CapturingResponse : HttpResponseFeature
    {
        public List<Func<Task>> Callbacks { get; } = [];

        public override void OnStarting(Func<object, Task> callback, object state) => Callbacks.Add(() => callback(state));
    }

    private static async Task<HttpContext> Run()
    {
        var app = new ApplicationBuilder(new ServiceCollection().BuildServiceProvider());
        app.UseBmpSecurityHeaders();
        var pipeline = app.Build();

        var response = new CapturingResponse();
        var context = new DefaultHttpContext();
        context.Features.Set<IHttpResponseFeature>(response);
        await pipeline(context);
        foreach (var callback in response.Callbacks)
        {
            await callback();
        }

        return context;
    }

    [Fact]
    public async Task Every_page_carries_the_hardening_headers_and_a_content_policy_without_unsafe_scripts()
    {
        var context = await Run();
        var headers = context.Response.Headers;

        headers["X-Content-Type-Options"].ToString().ShouldBe("nosniff");
        headers["X-Frame-Options"].ToString().ShouldBe("DENY");
        headers["Referrer-Policy"].ToString().ShouldNotBeNullOrWhiteSpace();
        var policy = headers["Content-Security-Policy"].ToString();
        policy.ShouldContain("default-src 'self'");
        policy.ShouldContain("frame-ancestors 'none'");
        policy.ShouldContain("object-src 'none'");
        var scripts = policy.Split(';').Select(p => p.Trim()).Single(p => p.StartsWith("script-src", StringComparison.Ordinal));
        scripts.ShouldNotContain("unsafe-inline");
        scripts.ShouldNotContain("unsafe-eval");
        scripts.ShouldContain($"'nonce-{context.Items[SecurityHeaders.NonceKey]}'");
    }

    [Fact]
    public async Task The_nonce_is_new_for_every_request()
    {
        var first = (await Run()).Items[SecurityHeaders.NonceKey];
        var second = (await Run()).Items[SecurityHeaders.NonceKey];

        first.ShouldNotBe(second);
        ((string)first!).Length.ShouldBeGreaterThanOrEqualTo(20);
    }
}
