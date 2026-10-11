using Bmp.Api;
using Bmp.Application;
using Bmp.Infrastructure;
using Bmp.Infrastructure.Health;
using Bmp.Infrastructure.Logging;
using Bmp.Infrastructure.Identity;

var builder = WebApplication.CreateBuilder(args);
builder.AddBmpLogging("api");
builder.Services.AddBmpHealthChecks();

builder.Services.AddApplication().AddInfrastructure(builder.Configuration).AddBmpIdentity(builder.Configuration).AddBmpTokens(builder.Configuration);
builder.Services.AddBmpBearerAuthentication(requireHttps: !builder.Environment.IsDevelopment());
builder.Services.AddBmpApi(builder.Configuration, builder.Environment);

var app = builder.Build();

if (builder.Configuration.GetValue<bool>("Forwarded:Enabled"))
{
    app.UseForwardedHeaders();
}

app.Use(async (context, next) =>
{
    context.Response.OnStarting(() =>
    {
        // A JSON API: nothing to sniff, frame or cache (OWASP A05); tokens and personal data must not sit in a shared cache.
        context.Response.Headers["X-Content-Type-Options"] = "nosniff";
        context.Response.Headers["Cache-Control"] = "no-store";
        context.Response.Headers["Referrer-Policy"] = "no-referrer";
        context.Response.Headers["Content-Security-Policy"] = "default-src 'none'; frame-ancestors 'none'";
        return Task.CompletedTask;
    });
    await next();
});

app.UseExceptionHandler(); // a 500 is a problem with the trace id and nothing else
app.UseStatusCodePages(); // 401, 403, 404 and 405 without a body become problem details too

if (app.Environment.IsDevelopment() || builder.Configuration.GetValue<bool>("OpenApi:Enabled"))
{
    app.MapOpenApi().AllowAnonymous();
}

app.UseHttpsRedirection();
app.UseAuthentication();
app.UseRateLimiter();
app.UseAuthorization();

app.MapBmpHealth();
app.MapWebhooks();
app.MapApiV1();

app.Run();

/// <summary>Public so the API tests can start the real host.</summary>
public partial class Program;
