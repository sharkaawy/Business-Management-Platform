using System.Security.Cryptography;
using System.Text;
using Bmp.Domain.Common;
using Bmp.Domain.Platform;
using Microsoft.EntityFrameworkCore;

namespace Bmp.Application.Abstractions;

/// <summary>What a client gets after signing in or refreshing: a short access token and a refresh token that can be used once.</summary>
public sealed record TokenPair(string AccessToken, DateTime AccessTokenExpiresAtUtc, string RefreshToken, DateTime RefreshTokenExpiresAtUtc, Guid? ActivityId);

/// <summary>
/// Issues and renews the API's tokens (Architecture §8). Failures are values: <c>AUTH-1</c> wrong credentials, <c>AUTH-2</c> locked out,
/// <c>AUTH-4</c> not a member of that Activity, <c>AUTH-5</c> unusable refresh token, <c>AUTH-6</c> a used refresh token was shown again (the chain is revoked).
/// </summary>
public interface ITokenService
{
    /// <summary>Checks the password like the web sign-in does (same lockout) and issues tokens for the user's Activity, or for <paramref name="activityId"/> if they belong to it.</summary>
    Task<Result<TokenPair>> SignInAsync(string email, string password, Guid? activityId, CancellationToken cancellationToken = default);

    /// <summary>Uses a refresh token once and returns the next pair; with <paramref name="activityId"/> it also switches Activity after a membership check (ISO-2).</summary>
    Task<Result<TokenPair>> RefreshAsync(string refreshToken, Guid? activityId, CancellationToken cancellationToken = default);

    /// <summary>Revokes a refresh token. Always succeeds, so it cannot be used to find out which tokens exist.</summary>
    Task RevokeAsync(string refreshToken, CancellationToken cancellationToken = default);
}

public enum IdempotencyOutcome
{
    /// <summary>First time this key is seen: the work may run.</summary>
    Started,

    /// <summary>The same request was already done; <see cref="IdempotencyDecision.Stored"/> has its answer.</summary>
    Replay,

    /// <summary>The first request with this key is still running.</summary>
    InProgress,

    /// <summary>The key was used for a different request or operation.</summary>
    Mismatch,
}

public sealed record StoredResponse(int Status, string? Body, string? ContentType);

public sealed record IdempotencyDecision(IdempotencyOutcome Outcome, Guid RecordId, StoredResponse? Stored);

/// <summary>
/// The idempotency gate of invoice issue and payment creation. <c>Begin</c> claims the key with a unique insert, so two requests with one key cannot both
/// run; <c>Complete</c> stores the answer for replay; <c>Abandon</c> frees the key after a server error so the client may try again.
/// </summary>
public interface IIdempotencyStore
{
    Task<IdempotencyDecision> BeginAsync(string key, string endpoint, string requestBody, CancellationToken cancellationToken = default);

    Task CompleteAsync(Guid recordId, int status, string? body, string? contentType, CancellationToken cancellationToken = default);

    Task AbandonAsync(Guid recordId, CancellationToken cancellationToken = default);
}

internal sealed class IdempotencyStore(IAppDbContext db, ITenantContext tenant, ICurrentUser user, IClock clock) : IIdempotencyStore
{
    public async Task<IdempotencyDecision> BeginAsync(string key, string endpoint, string requestBody, CancellationToken cancellationToken = default)
    {
        var activityId = tenant.ActivityId;
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(requestBody ?? string.Empty)));
        var record = IdempotencyRecord.Begin(activityId, key, user.UserId, endpoint, hash);
        db.Set<IdempotencyRecord>().Add(record);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return new IdempotencyDecision(IdempotencyOutcome.Started, record.Id, null);
        }
        catch (DbUpdateException)
        {
            db.DiscardChanges();
        }

        var existing = await db.Set<IdempotencyRecord>().AsNoTracking().SingleOrDefaultAsync(r => r.ActivityId == activityId && r.Key == key, cancellationToken);
        if (existing is null)
        {
            throw new InvalidOperationException("The idempotency key could not be claimed and does not exist.");
        }

        if (existing.Endpoint != endpoint || existing.RequestHash != hash)
        {
            return new IdempotencyDecision(IdempotencyOutcome.Mismatch, existing.Id, null);
        }

        return existing.Status == IdempotencyStatus.Completed
            ? new IdempotencyDecision(IdempotencyOutcome.Replay, existing.Id, new StoredResponse(existing.ResponseStatus ?? 200, existing.ResponseBody, existing.ResponseContentType))
            : new IdempotencyDecision(IdempotencyOutcome.InProgress, existing.Id, null);
    }

    public async Task CompleteAsync(Guid recordId, int status, string? body, string? contentType, CancellationToken cancellationToken = default)
    {
        var record = await db.Set<IdempotencyRecord>().SingleAsync(r => r.Id == recordId, cancellationToken);
        record.Complete(status, body, contentType, clock.UtcNow.UtcDateTime);
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task AbandonAsync(Guid recordId, CancellationToken cancellationToken = default)
    {
        var record = await db.Set<IdempotencyRecord>().SingleOrDefaultAsync(r => r.Id == recordId, cancellationToken);
        if (record is not null)
        {
            db.Set<IdempotencyRecord>().Remove(record);
            await db.SaveChangesAsync(cancellationToken);
        }
    }
}

/// <summary>Deletes idempotency records older than a day. Run by the Jobs host; a key is only meant to cover a client's retries.</summary>
public sealed class IdempotencyCleanupJob(IAppDbContext db, ITenantContext tenant, IClock clock)
{
    public static readonly TimeSpan Retention = TimeSpan.FromHours(24);

    public async Task<int> RunAsync(CancellationToken cancellationToken = default)
    {
        if (tenant.HasTenant)
        {
            throw new InvalidOperationException("The idempotency cleanup runs outside any tenant context.");
        }

        var cutoff = clock.UtcNow.UtcDateTime - Retention;
        var old = await db.Set<IdempotencyRecord>().Where(r => r.CreatedAtUtc < cutoff).OrderBy(r => r.CreatedAtUtc).Take(1000).ToListAsync(cancellationToken);
        db.Set<IdempotencyRecord>().RemoveRange(old);
        await db.SaveChangesAsync(cancellationToken);
        return old.Count;
    }
}

/// <summary>Deletes refresh tokens that expired or were revoked more than a month ago. A used token is kept for a while so a replay of it is still recognised.</summary>
public sealed class RefreshTokenCleanupJob(IAppDbContext db, ITenantContext tenant, IClock clock)
{
    public static readonly TimeSpan Retention = TimeSpan.FromDays(30);

    public async Task<int> RunAsync(CancellationToken cancellationToken = default)
    {
        if (tenant.HasTenant)
        {
            throw new InvalidOperationException("The refresh token cleanup runs outside any tenant context.");
        }

        var cutoff = clock.UtcNow.UtcDateTime - Retention;
        var old = await db.Set<RefreshToken>().Where(t => t.ExpiresAtUtc < cutoff || (t.RevokedAtUtc != null && t.RevokedAtUtc < cutoff)).OrderBy(t => t.ExpiresAtUtc).Take(1000).ToListAsync(cancellationToken);
        db.Set<RefreshToken>().RemoveRange(old);
        await db.SaveChangesAsync(cancellationToken);
        return old.Count;
    }
}
