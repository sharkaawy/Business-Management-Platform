using Bmp.Application.Abstractions;
using Bmp.Application.Inventory;
using Bmp.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Bmp.Infrastructure.Inventory;

/// <summary>
/// R7: the stored stock figures against the ledger, computed by the database in one read-only statement. Raw SQL is
/// deliberate and allowlisted: it sums the whole ledger, which the EF model cannot do on the value-object columns. Every
/// subquery names the tenant explicitly (ISO-1).
/// </summary>
internal sealed class StockReconciliationService(AppDbContext db, ITenantContext tenant) : IStockReconciliation
{
    private const string Empty = "00000000-0000-0000-0000-000000000000";

    public async Task<IReadOnlyList<StockDrift>> FindDriftAsync(CancellationToken cancellationToken = default)
    {
        var rows = await db.Database.SqlQueryRaw<DriftRow>(
                $"""
                WITH Led AS (
                    SELECT WarehouseId, ProductId, LocationId, SUM(CAST(Direction AS decimal(18,3)) * Quantity) AS Qty
                    FROM [inventory].[StockMovement] WHERE ActivityId = @activity
                    GROUP BY WarehouseId, ProductId, LocationId),
                LedV AS (
                    SELECT WarehouseId, ProductId, SUM(CAST(Direction AS decimal(18,3)) * TotalCost) AS Val
                    FROM [inventory].[StockMovement] WHERE ActivityId = @activity
                    GROUP BY WarehouseId, ProductId),
                Bal AS (
                    SELECT WarehouseId, ProductId, LocationId, Quantity, ReservedQuantity
                    FROM [inventory].[StockBalance] WHERE ActivityId = @activity),
                BalW AS (
                    SELECT WarehouseId, ProductId, SUM(Quantity) AS Qty FROM Bal GROUP BY WarehouseId, ProductId),
                Res AS (
                    SELECT WarehouseId, ProductId, LocationId, SUM(Quantity) AS Qty
                    FROM [inventory].[StockReservation] WHERE ActivityId = @activity AND Status = 'Active'
                    GROUP BY WarehouseId, ProductId, LocationId),
                Val AS (
                    SELECT WarehouseId, ProductId, Quantity, TotalValue
                    FROM [inventory].[StockValuation] WHERE ActivityId = @activity)
                SELECT 'BalanceVsLedger' AS Kind, COALESCE(b.WarehouseId, l.WarehouseId) AS WarehouseId, COALESCE(b.ProductId, l.ProductId) AS ProductId,
                       COALESCE(b.LocationId, l.LocationId) AS LocationId, ISNULL(l.Qty, 0) AS Expected, ISNULL(b.Quantity, 0) AS Actual
                FROM Bal b FULL JOIN Led l
                  ON l.WarehouseId = b.WarehouseId AND l.ProductId = b.ProductId AND ISNULL(l.LocationId, '{Empty}') = ISNULL(b.LocationId, '{Empty}')
                WHERE ISNULL(l.Qty, 0) <> ISNULL(b.Quantity, 0)
                UNION ALL
                SELECT 'ValuationQuantityVsBalances', COALESCE(v.WarehouseId, w.WarehouseId), COALESCE(v.ProductId, w.ProductId), NULL, ISNULL(w.Qty, 0), ISNULL(v.Quantity, 0)
                FROM Val v FULL JOIN BalW w ON w.WarehouseId = v.WarehouseId AND w.ProductId = v.ProductId
                WHERE ISNULL(w.Qty, 0) <> ISNULL(v.Quantity, 0)
                UNION ALL
                SELECT 'ValuationValueVsLedger', COALESCE(v.WarehouseId, l.WarehouseId), COALESCE(v.ProductId, l.ProductId), NULL, ISNULL(l.Val, 0), ISNULL(v.TotalValue, 0)
                FROM Val v FULL JOIN LedV l ON l.WarehouseId = v.WarehouseId AND l.ProductId = v.ProductId
                WHERE ISNULL(l.Val, 0) <> ISNULL(v.TotalValue, 0)
                UNION ALL
                SELECT 'ReservedVsReservations', COALESCE(b.WarehouseId, r.WarehouseId), COALESCE(b.ProductId, r.ProductId), COALESCE(b.LocationId, r.LocationId),
                       ISNULL(r.Qty, 0), ISNULL(b.ReservedQuantity, 0)
                FROM Bal b FULL JOIN Res r
                  ON r.WarehouseId = b.WarehouseId AND r.ProductId = b.ProductId AND ISNULL(r.LocationId, '{Empty}') = ISNULL(b.LocationId, '{Empty}')
                WHERE ISNULL(r.Qty, 0) <> ISNULL(b.ReservedQuantity, 0)
                """,
                new SqlParameter("@activity", tenant.ActivityId))
            .ToListAsync(cancellationToken);

        return
        [
            .. rows.Select(r => new StockDrift(Enum.Parse<StockDriftKind>(r.Kind), r.WarehouseId, r.ProductId, r.LocationId, r.Expected, r.Actual))
                .OrderBy(d => d.Kind).ThenBy(d => d.WarehouseId).ThenBy(d => d.ProductId),
        ];
    }

    private sealed record DriftRow(string Kind, Guid WarehouseId, Guid ProductId, Guid? LocationId, decimal Expected, decimal Actual);
}
