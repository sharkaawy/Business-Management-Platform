namespace Bmp.Application.Abstractions;

public sealed record UserInfo(Guid UserId, string FullName, string Email);

/// <summary>
/// Names and emails for user ids. Users belong to the platform, not to an Activity (USR-1), so handlers that list
/// members resolve the ids they found in their own tenant through this port instead of touching Identity types.
/// </summary>
public interface IUserDirectory
{
    Task<IReadOnlyDictionary<Guid, UserInfo>> GetAsync(IEnumerable<Guid> userIds, CancellationToken cancellationToken = default);

    /// <summary>Null when no user has this address. Only for matching an invitee to an existing member; never shown to callers.</summary>
    Task<Guid?> FindIdByEmailAsync(string email, CancellationToken cancellationToken = default);
}
