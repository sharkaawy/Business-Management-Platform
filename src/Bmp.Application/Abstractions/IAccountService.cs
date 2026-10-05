using Bmp.Domain.Common;
using Bmp.Domain.Platform;

namespace Bmp.Application.Abstractions;

/// <summary>An Activity a user can enter: one active membership (USR-1).</summary>
public sealed record UserActivity(Guid ActivityId, string Name, string? NameAr, ActivityStatus Status, bool IsOwner)
{
    public bool CanEnter => Status is ActivityStatus.PendingApproval or ActivityStatus.Active or ActivityStatus.Suspended;
}

/// <summary>
/// Which Activities a user belongs to. A user has no tenant yet when they ask, so this is one of the few classes
/// that reads across tenants (AR-23, allowlisted); it returns memberships of that one user and nothing else.
/// </summary>
public interface IUserActivities
{
    Task<IReadOnlyList<UserActivity>> ListAsync(Guid userId, CancellationToken cancellationToken = default);

    Task SetActiveAsync(Guid userId, Guid activityId, CancellationToken cancellationToken = default);

    Task<Guid?> GetActiveAsync(Guid userId, CancellationToken cancellationToken = default);
}

public sealed record RegisterAccountRequest(string Email, string Password, string FullName);

/// <summary>
/// Sign-up, sign-in and Activity switching for the Web host (cookie). The Activity of a request comes from the
/// <c>bmp:activity</c> claim issued here and nowhere else (ISO-2, AR-20); switching re-issues the cookie after a
/// membership check.
/// </summary>
public interface IAccountService
{
    Task<Result<Guid>> RegisterAsync(RegisterAccountRequest request, CancellationToken cancellationToken = default);

    /// <summary>One generic failure for an unknown user and a wrong password; lockout is reported separately (AUTH-2).</summary>
    Task<Result> SignInAsync(string email, string password, bool rememberMe, CancellationToken cancellationToken = default);

    Task SignOutAsync();

    Task<Result> SwitchActivityAsync(Guid activityId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<UserActivity>> MyActivitiesAsync(CancellationToken cancellationToken = default);
}