namespace Bmp.Application.Abstractions;

/// <summary>
/// Records a business action (approve, issue, refund…) in the audit log. Entries are buffered and written
/// by the next <c>SaveChanges</c>, in the same transaction as the change (AUD-2). Field-level changes of
/// <c>IAudited</c> entities are recorded automatically and need no call here.
/// </summary>
public interface IAuditWriter
{
    void Record(
        string action,
        string? entityType = null,
        string? entityId = null,
        object? oldValues = null,
        object? newValues = null,
        string? reason = null);
}
