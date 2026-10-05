using Microsoft.AspNetCore.Identity;

namespace Bmp.Infrastructure.Identity;

public enum UserStatus
{
    Active,
    Disabled,
}

/// <summary>
/// ERD §3.1. Lives in Infrastructure because Domain does not reference Identity (AR-4); the rest of the system
/// refers to users by id. Users are never deleted (USR-5). Business access comes only from memberships (USR-1).
/// </summary>
public sealed class AppUser : IdentityUser<Guid>
{
    public string FullName { get; set; } = string.Empty;

    public string PreferredCulture { get; set; } = "ar-OM";

    public Guid? LastActiveActivityId { get; set; }

    public UserStatus Status { get; set; } = UserStatus.Active;
}

public static class IdentityRoles
{
    /// <summary>P-3: platform operations; never part of an Activity role.</summary>
    public const string PlatformAdmin = "PlatformAdmin";
}
