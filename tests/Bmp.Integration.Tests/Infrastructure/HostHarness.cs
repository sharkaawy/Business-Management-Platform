using System.Security.Claims;
using Bmp.Application;
using Bmp.Application.Abstractions;
using Bmp.Application.Abstractions.Messaging;
using Bmp.Infrastructure;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Bmp.Integration.Tests.Infrastructure;

/// <summary>
/// A host in miniature: the real Application and Infrastructure composition over a test database, with a signed-in
/// principal chosen per call. One provider serves many calls, so wide matrices stay fast.
/// </summary>
internal sealed class HostHarness : IDisposable
{
    public static readonly string StorageRoot = Path.Combine(Path.GetTempPath(), "bmp-tests-attachments");

    private readonly ServiceProvider _provider;

    public HostHarness(string connectionString, Action<IServiceCollection>? configure = null)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:DefaultConnection"] = connectionString, ["Storage:AttachmentsRoot"] = StorageRoot })
            .Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAuthorization();
        services.AddApplication().AddInfrastructure(configuration);
        configure?.Invoke(services);
        _provider = services.BuildServiceProvider();
    }

    public IServiceScope Scope(Guid user, Guid? activity = null, bool platformAdmin = false, string? email = null)
    {
        var scope = _provider.CreateScope();
        var claims = new List<Claim> { new(ClaimTypes.NameIdentifier, user.ToString()), new(BmpClaims.EmailVerified, "true") };
        if (email is not null)
        {
            claims.Add(new Claim(ClaimTypes.Email, email));
        }

        if (activity is not null)
        {
            claims.Add(new Claim(BmpClaims.ActivityId, activity.ToString()!));
        }

        if (platformAdmin)
        {
            claims.Add(new Claim(ClaimTypes.Role, "PlatformAdmin"));
        }

        scope.ServiceProvider.GetRequiredService<IHttpContextAccessor>().HttpContext =
            new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(claims, "test")) };
        return scope;
    }

    public async Task<TResult> Run<TRequest, TResult>(Guid user, TRequest request, Guid? activity = null, bool platformAdmin = false, string? email = null)
    {
        using var scope = Scope(user, activity, platformAdmin, email);
        return await scope.ServiceProvider.GetRequiredService<IHandler<TRequest, TResult>>().HandleAsync(request);
    }

    public void Dispose() => _provider.Dispose();
}
