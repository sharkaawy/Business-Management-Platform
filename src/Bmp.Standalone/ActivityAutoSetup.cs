using System.Security.Claims;
using Bmp.Application.Abstractions;
using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Activities;
using Bmp.Domain.Common;

namespace Bmp.Standalone;

/// <summary>
/// For a machine that runs BMP for one business: nobody sits at the Platform Administrator's screen to approve a new Activity, so a new
/// Activity is approved (and its trial started) on the spot, and a person who signs up gets a ready Activity to edit instead of an empty page.
/// <c>Standalone:AutoApproveActivities</c> turns it on or off; when it is not set, it is on in Local mode and off in Hosted mode, where the sign-up
/// page is open to the internet and approval stays with the administrator.
/// </summary>
public sealed class ActivityAutoSetup(IServiceProvider services, IConfiguration configuration)
{
    public bool Enabled =>
        configuration.GetValue<bool?>("Standalone:AutoApproveActivities")
        ?? !string.Equals(configuration["Standalone:Mode"], "Hosted", StringComparison.OrdinalIgnoreCase);

    /// <summary>Approves an Activity the way the Platform Administrator would (ACT-3): it becomes active and its trial begins.</summary>
    public Task<Result> ApproveAsync(Guid activityId, CancellationToken cancellationToken = default) =>
        RunAsync<ApproveActivityCommand, Result>(Guid.NewGuid(), new ApproveActivityCommand(activityId), platformAdmin: true, cancellationToken);

    /// <summary>True when sample data may be loaded: on a machine that runs BMP for one business, never on a web host open to the internet.</summary>
    public bool SampleDataAllowed => !string.Equals(configuration["Standalone:Mode"], "Hosted", StringComparison.OrdinalIgnoreCase);

    /// <summary>Gives an Activity a plan the way the Platform Administrator would (it already has one, and a sample needs every service).</summary>
    public Task<Result> ChangePlanAsync(Guid activityId, string planCode, CancellationToken cancellationToken = default) =>
        RunAsync<Bmp.Application.Subscriptions.ChangePlanCommand, Result>(
            Guid.NewGuid(), new Bmp.Application.Subscriptions.ChangePlanCommand(activityId, planCode, true), platformAdmin: true, cancellationToken);

    /// <summary>The Activity every new account starts with: registered by that person, approved, and made the one they enter at sign-in.</summary>
    public async Task<Result<Guid>> CreateDefaultAsync(Guid userId, string fullName, CancellationToken cancellationToken = default)
    {
        var registration = "MY-" + userId.ToString("N")[..8].ToUpperInvariant();
        var created = await RunAsync<RegisterActivityCommand, Result<Guid>>(
            userId, new RegisterActivityCommand("My business", "نشاطي", registration, null, "OM"), platformAdmin: false, cancellationToken);
        if (created.IsFailure)
        {
            return created;
        }

        var approved = await ApproveAsync(created.Value, cancellationToken);
        if (approved.IsFailure)
        {
            return approved.Error;
        }

        using var scope = services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<IUserActivities>().SetActiveAsync(userId, created.Value, cancellationToken);
        return created.Value;
    }

    /// <summary>
    /// Runs one handler as a signed-in person, the way a request would (the same way the demonstration data does). It runs apart from the
    /// execution context of the request that asked: setting <c>IHttpContextAccessor.HttpContext</c> would otherwise clear the real request's context.
    /// </summary>
    private Task<TResult> RunAsync<TRequest, TResult>(Guid user, TRequest request, bool platformAdmin, CancellationToken cancellationToken)
    {
        using (ExecutionContext.SuppressFlow())
        {
            return Task.Run(() => HandleAsync<TRequest, TResult>(user, request, platformAdmin, cancellationToken), CancellationToken.None);
        }
    }

    private async Task<TResult> HandleAsync<TRequest, TResult>(Guid user, TRequest request, bool platformAdmin, CancellationToken cancellationToken)
    {
        using var scope = services.CreateScope();
        var claims = new List<Claim> { new(ClaimTypes.NameIdentifier, user.ToString()), new(BmpClaims.EmailVerified, "true") };
        if (platformAdmin)
        {
            claims.Add(new Claim(ClaimTypes.Role, "PlatformAdmin"));
        }

        scope.ServiceProvider.GetRequiredService<IHttpContextAccessor>().HttpContext =
            new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(claims, "auto-setup")) };
        return await scope.ServiceProvider.GetRequiredService<IHandler<TRequest, TResult>>().HandleAsync(request, cancellationToken);
    }
}
