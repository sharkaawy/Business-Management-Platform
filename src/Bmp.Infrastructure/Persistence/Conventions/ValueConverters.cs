using Bmp.Domain.Common;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Bmp.Infrastructure.Persistence.Conventions;

internal sealed class MoneyConverter() : ValueConverter<Money, decimal>(m => m.Amount, d => Money.Of(d));

internal sealed class CostConverter() : ValueConverter<Cost, decimal>(c => c.Value, d => Cost.Of(d));

internal sealed class QuantityConverter() : ValueConverter<Quantity, decimal>(q => q.Value, d => Quantity.Of(d));

/// <summary>D8, GEN-3: only UTC instants reach the database, and they come back marked UTC.</summary>
internal sealed class UtcDateTimeConverter() : ValueConverter<DateTime, DateTime>(v => ToUtc(v), v => DateTime.SpecifyKind(v, DateTimeKind.Utc))
{
    private static DateTime ToUtc(DateTime value) => value.Kind == DateTimeKind.Local
        ? throw new InvalidOperationException("Local DateTime values cannot be stored. Use IClock (D8).")
        : DateTime.SpecifyKind(value, DateTimeKind.Utc);
}
