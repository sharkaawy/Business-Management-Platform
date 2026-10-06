using Bmp.Application.Abstractions;
using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Authorization;
using Bmp.Domain.Common;
using Bmp.Domain.Platform;
using Microsoft.EntityFrameworkCore;

namespace Bmp.Application.Inventory;

/// <summary>What disagrees with what (R7). Each kind compares a stored figure with the one the ledger or its parts imply.</summary>
public enum StockDriftKind
{
    /// <summary>A location balance differs from Σ of its movements.</summary>
    BalanceVsLedger,

    /// <summary>The valuation quantity differs from Σ of the location balances.</summary>
    ValuationQuantityVsBalances,

    /// <summary>The valuation total differs from Σ of movement costs (to the fils).</summary>
    ValuationValueVsLedger,

    /// <summary>A balance's reserved quantity differs from Σ of its active reservations.</summary>
    ReservedVsReservations,
}

public sealed record StockDrift(StockDriftKind Kind, Guid WarehouseId, Guid ProductId, Guid? LocationId, decimal Expected, decimal Actual)
{
    public decimal Difference => Actual - Expected;
}

/// <summary>R7: finds every place the stored stock figures disagree with the ledger, for the current Activity. Read-only.</summary>
public interface IStockReconciliation
{
    Task<IReadOnlyList<StockDrift>> FindDriftAsync(CancellationToken cancellationToken = default);
}

public sealed record ReconcileStockQuery : IQuery<Result<IReadOnlyList<StockDrift>>>;

[RequiresPermission(Permissions.Inventory.ViewValuation)]
[RequiresModule(ModuleCodes.Inventory)]
public sealed class ReconcileStockHandler(IStockReconciliation reconciliation) : IHandler<ReconcileStockQuery, Result<IReadOnlyList<StockDrift>>>
{
    public async Task<Result<IReadOnlyList<StockDrift>>> HandleAsync(ReconcileStockQuery request, CancellationToken cancellationToken = default) =>
        Result.Success(await reconciliation.FindDriftAsync(cancellationToken));
}

public sealed record StockReconciliationJobResult(int ActivitiesChecked, int ActivitiesWithDrift, int Drifts)
{
    public bool IsClean => Drifts == 0;
}

/// <summary>
/// Architecture §10 (nightly, R7): checks every active Activity and raises an alert for any that drifted. The alert is a
/// <c>Stock.ReconciliationDrift</c> audit entry in that Activity, one per run, naming how many figures disagree; the Jobs host
/// turns it into a notification. Idempotent and read-only apart from that entry. Runs outside any tenant (AR-22).
/// </summary>
public sealed class StockReconciliationJob(
    IAppDbContext db,
    ITenantContext tenant,
    ITenantScope scope,
    IStockReconciliation reconciliation,
    IAuditWriter audit)
{
    public async Task<StockReconciliationJobResult> RunAsync(CancellationToken cancellationToken = default)
    {
        if (tenant.HasTenant)
        {
            throw new InvalidOperationException("The stock reconciliation job runs outside any tenant context.");
        }

        var activities = await db.Set<Activity>().AsNoTracking()
            .Where(a => a.Status == ActivityStatus.Active || a.Status == ActivityStatus.Suspended)
            .Select(a => a.Id)
            .ToListAsync(cancellationToken);

        int withDrift = 0, drifts = 0;
        foreach (var id in activities)
        {
            try
            {
                using var _ = scope.BeginPlatform(id);
                var found = await reconciliation.FindDriftAsync(cancellationToken);
                if (found.Count == 0)
                {
                    continue;
                }

                withDrift++;
                drifts += found.Count;
                audit.Record(
                    "Stock.ReconciliationDrift", nameof(StockDrift), id.ToString(),
                    newValues: new { Count = found.Count, ByKind = found.GroupBy(d => d.Kind).ToDictionary(g => g.Key.ToString(), g => g.Count()) },
                    reason: $"{found.Count} stock figures disagree with the ledger");
                await db.SaveChangesAsync(cancellationToken);
            }
            finally
            {
                db.DiscardChanges(); // the next Activity runs under another tenant (AR-22)
            }
        }

        return new StockReconciliationJobResult(activities.Count, withDrift, drifts);
    }
}
