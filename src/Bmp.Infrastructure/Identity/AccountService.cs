using Bmp.Application.Abstractions;
using Bmp.Infrastructure.Persistence;
using Bmp.Domain.Common;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace Bmp.Infrastructure.Identity;

public sealed class AccountOptions
{
    /// <summary>
    /// Development only: mark a new address as confirmed without an email round trip. Production leaves this off, so
    /// an address must be confirmed (email delivery arrives with the outbox) before it can accept an invitation.
    /// </summary>
    public bool AutoConfirmEmail { get; set; }
}

internal sealed class AccountService(
    UserManager<AppUser> users,
    SignInManager<AppUser> signIn,
    IUserActivities activities,
    ICurrentUser current,
    IOptions<AccountOptions> options,
    AppDbContext db,
    IRequestContext request,
    IClock clock) : IAccountService
{
    public async Task<Result<Guid>> RegisterAsync(RegisterAccountRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var details = new Dictionary<string, string[]>();
        if (string.IsNullOrWhiteSpace(request.Email) || !request.Email.Contains('@', StringComparison.Ordinal))
        {
            details[nameof(request.Email)] = ["Errors.Auth.InvalidEmail"];
        }

        if (string.IsNullOrWhiteSpace(request.FullName))
        {
            details[nameof(request.FullName)] = ["Errors.Required"];
        }

        if (details.Count > 0)
        {
            return Error.Validation("AUTH-3", "Errors.Validation", details);
        }

        var email = request.Email.Trim();
        var user = new AppUser
        {
            Id = Guid.NewGuid(),
            UserName = email,
            Email = email,
            FullName = request.FullName.Trim(),
            EmailConfirmed = options.Value.AutoConfirmEmail,
        };

        var created = await users.CreateAsync(user, request.Password ?? string.Empty);
        if (created.Succeeded)
        {
            return user.Id;
        }

        if (created.Errors.Any(e => e.Code is nameof(IdentityErrorDescriber.DuplicateEmail) or nameof(IdentityErrorDescriber.DuplicateUserName)))
        {
            return Error.Conflict("AUTH-3", "Errors.Auth.EmailTaken");
        }

        return Error.Validation(
            "AUTH-3",
            "Errors.Validation",
            new Dictionary<string, string[]> { ["Password"] = [.. created.Errors.Select(e => $"Errors.Auth.{e.Code}")] });
    }

    public async Task<Result> SignInAsync(string email, string password, bool rememberMe, CancellationToken cancellationToken = default)
    {
        var user = string.IsNullOrWhiteSpace(email) ? null : await users.FindByEmailAsync(email.Trim());
        var invalid = Error.Forbidden("AUTH-1", "Errors.Auth.InvalidCredentials");

        if (user is null || user.Status != UserStatus.Active)
        {
            return invalid; // the same answer for unknown, disabled and wrong password: nothing to enumerate
        }

        var result = await signIn.PasswordSignInAsync(user, password ?? string.Empty, rememberMe, lockoutOnFailure: true);
        if (result.IsLockedOut)
        {
            // Rules §13.1, failed-login bursts: the lockout is the burst. Recorded against the account, not an Activity.
            await WriteAuditAsync(null, user.Id, "Security.LoginLockedOut", user.Id.ToString(), cancellationToken);
            return Error.Forbidden("AUTH-2", "Errors.Auth.LockedOut");
        }

        return result.Succeeded ? Result.Success() : invalid;
    }

    public Task SignOutAsync() => signIn.SignOutAsync();

    public async Task<Result> SwitchActivityAsync(Guid activityId, CancellationToken cancellationToken = default)
    {
        if (!current.IsAuthenticated)
        {
            return Error.Forbidden("AUTH-4", "Errors.Forbidden");
        }

        var memberships = await activities.ListAsync(current.UserId, cancellationToken);
        if (!memberships.Any(a => a.ActivityId == activityId && a.CanEnter))
        {
            // An Activity the user does not belong to is indistinguishable from one that does not exist (ISO-3).
            return Error.NotFound("AUTH-4", "Errors.Activities.NotFound");
        }

        await activities.SetActiveAsync(current.UserId, activityId, cancellationToken);
        await WriteAuditAsync(activityId, current.UserId, "Activity.Switched", activityId.ToString(), cancellationToken);
        var user = await users.FindByIdAsync(current.UserId.ToString());
        await signIn.RefreshSignInAsync(user!); // re-issues the cookie with the new bmp:activity claim
        return Result.Success();
    }

    public Task<IReadOnlyList<UserActivity>> MyActivitiesAsync(CancellationToken cancellationToken = default) =>
        current.IsAuthenticated ? activities.ListAsync(current.UserId, cancellationToken) : Task.FromResult<IReadOnlyList<UserActivity>>([]);

    /// <summary>
    /// Security and context events belong to the Activity they concern (or to no Activity), not to whichever tenant the
    /// request currently carries, so they are written with an explicit Activity id (AUD-3).
    /// </summary>
    private async Task WriteAuditAsync(Guid? activityId, Guid userId, string action, string entityId, CancellationToken cancellationToken)
    {
        db.Add(Bmp.Domain.Audit.AuditLog.Create(
            activityId, userId, $"user:{userId}", action, "User", entityId, null, null, null,
            request.IpAddress, request.UserAgent, request.CorrelationId, clock.UtcNow.UtcDateTime));
        await db.SaveChangesAsync(cancellationToken);
    }
}
