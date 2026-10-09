namespace Bmp.Application.Abstractions;

/// <summary>
/// Who is acting (GEN-8). Permissions, membership and branch scope are added in Phase 1.6.
/// Jobs and webhooks act as <see cref="Actors.SystemUserId"/>.
/// </summary>
public interface ICurrentUser
{
    Guid UserId { get; }

    bool IsAuthenticated { get; }

    /// <summary>The email was confirmed. Only a confirmed address may accept an invitation (USR-4).</summary>
    bool IsEmailVerified { get; }

    /// <summary>The Identity role <c>PlatformAdmin</c> (P-3). Never part of an Activity role.</summary>
    bool IsPlatformAdmin { get; }

    /// <summary>The signed-in user's email claim; null for jobs and anonymous requests.</summary>
    string? Email { get; }

    /// <summary><c>user:{id}</c> or <c>system:{name}</c>, as written to the audit log.</summary>
    string Actor { get; }
}

public static class Actors
{
    /// <summary>The user id stamped on rows written by jobs and webhooks.</summary>
    public static readonly Guid SystemUserId = new("00000000-0000-0000-0000-000000000001");

    /// <summary>A host puts this key in the request items to act as the system user on an anonymous route that is verified another way (a provider webhook).</summary>
    public const string SystemRequestItem = "bmp.system-actor";
}

/// <summary>Request metadata copied into audit entries (ERD §9).</summary>
public interface IRequestContext
{
    string? IpAddress { get; }

    string? UserAgent { get; }

    string? CorrelationId { get; }
}
