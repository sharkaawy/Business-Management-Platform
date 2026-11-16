using System.Diagnostics;
using System.Globalization;
using System.Security.Claims;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;

namespace Bmp.Api;

/// <summary>Per-minute limits (Architecture §8): per user (or per address when anonymous) overall, and stricter on sign-in and on webhooks.</summary>
public sealed class RateLimitOptions
{
    public const string Section = "RateLimits";

    public int PerMinute { get; set; } = 240;

    public int AuthPerMinute { get; set; } = 10;

    public int WebhookPerMinute { get; set; } = 120;
}

internal static class ApiSetup
{
    public const string AuthPolicy = "auth";
    public const string WebhookPolicy = "webhook";

    public static IServiceCollection AddBmpApi(this IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(environment);

        services.ConfigureHttpJsonOptions(options => options.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));

        // ProblemDetails for every error, with the trace id on each (Architecture §5.3).
        services.AddProblemDetails(options => options.CustomizeProblemDetails = context =>
        {
            context.ProblemDetails.Extensions["traceId"] = Activity.Current?.Id ?? context.HttpContext.TraceIdentifier;
        });

        services.Configure<RateLimitOptions>(configuration.GetSection(RateLimitOptions.Section));
        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.OnRejected = async (context, token) =>
            {
                if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retry))
                {
                    context.HttpContext.Response.Headers.RetryAfter = ((int)retry.TotalSeconds).ToString(CultureInfo.InvariantCulture);
                }

                var problems = context.HttpContext.RequestServices.GetRequiredService<IProblemDetailsService>();
                await problems.WriteAsync(new ProblemDetailsContext
                {
                    HttpContext = context.HttpContext,
                    ProblemDetails = new ProblemDetails { Status = StatusCodes.Status429TooManyRequests, Title = "Too many requests.", Type = "urn:bmp:error:RATE-1", Extensions = { ["code"] = "RATE-1" } },
                });
            };

            options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
            {
                var limits = context.RequestServices.GetRequiredService<IOptions<RateLimitOptions>>().Value;
                return RateLimitPartition.GetFixedWindowLimiter("all:" + Who(context), _ => Window(limits.PerMinute));
            });
            options.AddPolicy(AuthPolicy, context =>
                RateLimitPartition.GetFixedWindowLimiter("auth:" + Address(context), _ => Window(context.RequestServices.GetRequiredService<IOptions<RateLimitOptions>>().Value.AuthPerMinute)));
            options.AddPolicy(WebhookPolicy, context =>
                RateLimitPartition.GetFixedWindowLimiter("webhook:" + Address(context), _ => Window(context.RequestServices.GetRequiredService<IOptions<RateLimitOptions>>().Value.WebhookPerMinute)));
        });

        // Behind IIS or a proxy the caller's address is in X-Forwarded-For. Only the proxies named in Forwarded:KnownProxies (and this machine) are believed: a header
        // from anyone else would let a caller pick the address the rate limits see.
        if (configuration.GetValue<bool>("Forwarded:Enabled"))
        {
            services.Configure<ForwardedHeadersOptions>(options =>
            {
                options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
                foreach (var proxy in configuration.GetSection("Forwarded:KnownProxies").Get<string[]>() ?? [])
                {
                    options.KnownProxies.Add(System.Net.IPAddress.Parse(proxy));
                }
            });
        }

        services.AddScoped<IdempotencyFilter>();
        services.AddOpenApi("v1", options => options.AddDocumentTransformer((document, _, _) =>
        {
            document.Info.Title = "Business Management Platform API";
            document.Info.Version = "v1";
            document.Info.Description = "Versioned under /api/v1. Sign in at /api/v1/auth/token and send the access token as a Bearer token. Errors are RFC 9457 problem details with a business-rule 'code'. "
                + "Invoice issue and payment creation need an 'Idempotency-Key' header.";
            return Task.CompletedTask;
        }));
        return services;
    }

    private static FixedWindowRateLimiterOptions Window(int permits) => new() { PermitLimit = Math.Max(1, permits), Window = TimeSpan.FromMinutes(1), QueueLimit = 0 };

    private static string Address(HttpContext context) => context.Connection.RemoteIpAddress?.ToString() ?? "unknown";

    /// <summary>The signed-in user, or the address when nobody is signed in.</summary>
    private static string Who(HttpContext context) =>
        context.User.FindFirstValue(ClaimTypes.NameIdentifier) is { Length: > 0 } user ? "u:" + user : "ip:" + Address(context);
}
