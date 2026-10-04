namespace Bmp.Domain.Audit;

/// <summary>
/// One audit entry (ERD §9, AUD-1..4). Append-only: no setters, and the app's DB login has no
/// UPDATE/DELETE on the table. Written in the same transaction as the change it records (AUD-2).
/// </summary>
public sealed class AuditLog
{
    private AuditLog()
    {
        Actor = string.Empty;
        Action = string.Empty;
    }

    public long Id { get; private set; }

    public Guid? ActivityId { get; private set; }

    public Guid? UserId { get; private set; }

    /// <summary><c>user:{id}</c> or <c>system:{job}</c>.</summary>
    public string Actor { get; private set; }

    /// <summary>e.g. <c>Invoice.Issue</c>, <c>Product.Updated</c>.</summary>
    public string Action { get; private set; }

    public string? EntityType { get; private set; }

    public string? EntityId { get; private set; }

    public string? OldValues { get; private set; }

    public string? NewValues { get; private set; }

    public string? Reason { get; private set; }

    public string? IpAddress { get; private set; }

    public string? UserAgent { get; private set; }

    public string? CorrelationId { get; private set; }

    public DateTime OccurredAtUtc { get; private set; }

    public static AuditLog Create(
        Guid? activityId,
        Guid? userId,
        string actor,
        string action,
        string? entityType,
        string? entityId,
        string? oldValues,
        string? newValues,
        string? reason,
        string? ipAddress,
        string? userAgent,
        string? correlationId,
        DateTime occurredAtUtc)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(actor);
        ArgumentException.ThrowIfNullOrWhiteSpace(action);

        return new AuditLog
        {
            ActivityId = activityId,
            UserId = userId,
            Actor = actor,
            Action = action,
            EntityType = entityType,
            EntityId = entityId,
            OldValues = oldValues,
            NewValues = newValues,
            Reason = reason,
            IpAddress = ipAddress,
            UserAgent = userAgent,
            CorrelationId = correlationId,
            OccurredAtUtc = occurredAtUtc,
        };
    }
}
