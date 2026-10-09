using Bmp.Domain.Common;

namespace Bmp.Domain.Platform;

/// <summary>
/// A refresh token of the API (Architecture §8): short access tokens, rotating refresh tokens kept only as a hash. Each use revokes the token and
/// issues the next one, so a stolen token that is used after the real one is recognised (the old one is already revoked) and the whole chain is cut.
/// Platform data: it belongs to a user, who can belong to many Activities.
/// </summary>
public sealed class RefreshToken : Entity
{
    private RefreshToken()
    {
        TokenHash = string.Empty;
    }

    public Guid UserId { get; private set; }

    /// <summary>SHA-256 of the token, hex. The token itself is shown once and never stored.</summary>
    public string TokenHash { get; private set; }

    /// <summary>The Activity the access tokens of this chain are issued for.</summary>
    public Guid? ActivityId { get; private set; }

    public DateTime ExpiresAtUtc { get; private set; }

    public DateTime? RevokedAtUtc { get; private set; }

    /// <summary>The hash of the token that took this one's place when it was used; null when it was revoked for another reason.</summary>
    public string? ReplacedByHash { get; private set; }

    public bool IsActive(DateTime utcNow) => RevokedAtUtc is null && ExpiresAtUtc > utcNow;

    public static RefreshToken Issue(Guid userId, string tokenHash, Guid? activityId, DateTime expiresAtUtc) =>
        new() { UserId = userId, TokenHash = tokenHash, ActivityId = activityId, ExpiresAtUtc = expiresAtUtc };

    public void Revoke(DateTime utcNow, string? replacedByHash = null)
    {
        RevokedAtUtc ??= utcNow;
        ReplacedByHash ??= replacedByHash;
    }
}

public enum IdempotencyStatus
{
    /// <summary>The first request is still running.</summary>
    InProgress,

    /// <summary>The first request finished; its answer is stored and replayed.</summary>
    Completed,
}

/// <summary>
/// Architecture §8: an idempotency key on invoice issue and payment creation. The unique <c>(ActivityId, Key)</c> insert is the gate: the first request
/// takes the key, a repeat of it gets the stored answer instead of doing the work again, and the same key with a different request is refused.
/// Platform-level (it carries the Activity) so a cleanup job can sweep it without a tenant.
/// </summary>
public sealed class IdempotencyRecord : Entity
{
    private IdempotencyRecord()
    {
        Key = Endpoint = RequestHash = string.Empty;
    }

    public Guid ActivityId { get; private set; }

    public string Key { get; private set; }

    public Guid UserId { get; private set; }

    /// <summary>Method and route, for example <c>POST /api/v1/payments/receipts</c>: the same key must not be used on another operation.</summary>
    public string Endpoint { get; private set; }

    /// <summary>SHA-256 of the request body, hex.</summary>
    public string RequestHash { get; private set; }

    public IdempotencyStatus Status { get; private set; }

    public int? ResponseStatus { get; private set; }

    public string? ResponseBody { get; private set; }

    public string? ResponseContentType { get; private set; }

    public DateTime? CompletedAtUtc { get; private set; }

    public static IdempotencyRecord Begin(Guid activityId, string key, Guid userId, string endpoint, string requestHash) =>
        new() { ActivityId = activityId, Key = key, UserId = userId, Endpoint = endpoint, RequestHash = requestHash, Status = IdempotencyStatus.InProgress };

    public void Complete(int responseStatus, string? body, string? contentType, DateTime utcNow)
    {
        Status = IdempotencyStatus.Completed;
        ResponseStatus = responseStatus;
        ResponseBody = body;
        ResponseContentType = contentType;
        CompletedAtUtc = utcNow;
    }
}
