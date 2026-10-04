using System.Reflection;
using Bmp.Domain.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace Bmp.Infrastructure.Auditing;

/// <summary>Old/new values of an <see cref="IAudited"/> entity, with <see cref="SensitiveAttribute"/> masked (R25).</summary>
internal sealed record EntityChange(string Action, string EntityType, string? EntityId, string? OldValues, string? NewValues)
{
    private static readonly HashSet<string> Skipped =
    [
        nameof(Entity.CreatedAtUtc), nameof(Entity.CreatedBy), nameof(Entity.UpdatedAtUtc), nameof(Entity.UpdatedBy),
        nameof(TenantEntity.ActivityId), nameof(IHasRowVersion.RowVersion),
    ];

    public static EntityChange From(EntityEntry entry)
    {
        var type = entry.Metadata.ClrType.Name;
        var properties = entry.Properties.Where(p => !Skipped.Contains(p.Metadata.Name) && !p.Metadata.IsPrimaryKey()).ToList();

        Dictionary<string, object?>? oldValues = null;
        Dictionary<string, object?>? newValues = null;

        switch (entry.State)
        {
            case EntityState.Added:
                newValues = properties.ToDictionary(p => p.Metadata.Name, p => Value(p, p.CurrentValue));
                break;
            case EntityState.Modified:
                var changed = properties.Where(p => p.IsModified && !Equals(p.OriginalValue, p.CurrentValue)).ToList();
                oldValues = changed.ToDictionary(p => p.Metadata.Name, p => Value(p, p.OriginalValue));
                newValues = changed.ToDictionary(p => p.Metadata.Name, p => Value(p, p.CurrentValue));
                break;
            case EntityState.Deleted:
                oldValues = properties.ToDictionary(p => p.Metadata.Name, p => Value(p, p.OriginalValue));
                break;
        }

        var action = entry.State switch
        {
            EntityState.Added => "Created",
            EntityState.Modified => "Updated",
            _ => "Deleted",
        };

        return new EntityChange(
            $"{type}.{action}",
            type,
            entry.Property(nameof(Entity.Id)).CurrentValue?.ToString(),
            AuditJson.Serialize(oldValues),
            AuditJson.Serialize(newValues));
    }

    private static object? Value(PropertyEntry property, object? value)
    {
        if (property.Metadata.PropertyInfo?.GetCustomAttribute<SensitiveAttribute>() is not null)
        {
            return value is null ? null : AuditJson.Masked;
        }

        return value switch
        {
            Money m => m.Amount,
            Cost c => c.Value,
            Quantity q => q.Value,
            Enum e => e.ToString(),
            _ => value,
        };
    }
}
