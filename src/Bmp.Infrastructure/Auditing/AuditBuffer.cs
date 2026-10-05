using System.Text.Json;
using Bmp.Application.Abstractions;

namespace Bmp.Infrastructure.Auditing;

/// <summary>Scoped buffer behind <see cref="IAuditWriter"/>; drained by <c>AppDbContext.SaveChanges</c> (AUD-2).</summary>
internal sealed class AuditBuffer : IAuditWriter
{
    private readonly List<PendingAudit> _pending = [];

    public bool HasPending => _pending.Count > 0;

    public void Record(
        string action,
        string? entityType = null,
        string? entityId = null,
        object? oldValues = null,
        object? newValues = null,
        string? reason = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(action);
        _pending.Add(new PendingAudit(action, entityType, entityId, AuditJson.Serialize(oldValues), AuditJson.Serialize(newValues), reason));
    }

    public IReadOnlyList<PendingAudit> Drain()
    {
        var items = _pending.ToList();
        _pending.Clear();
        return items;
    }

    /// <summary>A replayed command records its audit entries again, so the failed attempt's are dropped.</summary>
    public void Clear() => _pending.Clear();

    /// <summary>Puts entries back when the save that drained them failed, so a retry still writes them.</summary>
    public void Restore(IEnumerable<PendingAudit> items) => _pending.InsertRange(0, items);
}

internal sealed record PendingAudit(
    string Action, string? EntityType, string? EntityId, string? OldValues, string? NewValues, string? Reason);

internal static class AuditJson
{
    public const string Masked = "***";

    private static readonly JsonSerializerOptions Options = new() { WriteIndented = false };

    public static string? Serialize(object? value) => value is null ? null : JsonSerializer.Serialize(value, Options);
}
