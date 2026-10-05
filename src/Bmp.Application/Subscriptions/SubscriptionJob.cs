using Bmp.Application.Abstractions;
using Bmp.Domain.Platform;
using Microsoft.EntityFrameworkCore;

namespace Bmp.Application.Subscriptions;

public sealed record SubscriptionJobResult(int EnteredGrace, int Expired, int Skipped, int Archived = 0)
{
    public bool ChangedNothing => EnteredGrace == 0 && Expired == 0 && Archived == 0;
}

/// <summary>
/// SUB-5, SUB-6, SUB-9. Runs by schedule in the Jobs host, outside any tenant (AR-22). Idempotent: a subscription is
/// only selected while it still needs the transition, and each Activity is saved with its row version, so a second
/// run, or two runs at once, change nothing twice. Expiry suspends the Activity and deletes no data (SUB-6, PLN-10).
/// </summary>
public sealed class SubscriptionJob(
    IAppDbContext db,
    ITenantContext tenant,
    ITenantScope scope,
    IAuditWriter audit,
    IClock clock)
{
    public async Task<SubscriptionJobResult> RunAsync(CancellationToken cancellationToken = default)
    {
        if (tenant.HasTenant)
        {
            throw new InvalidOperationException("The subscription job runs outside any tenant context.");
        }

        var now = clock.UtcNow.UtcDateTime;

        // The one cross-tenant read (AR-23): which Activities have a subscription that is due. Everything after this
        // runs inside that Activity's own tenant scope.
        var due = await db.Set<Subscription>()
            .IgnoreQueryFilters()
            .Where(s => ((s.Status == SubscriptionStatus.Trial || s.Status == SubscriptionStatus.Active) && s.EndAtUtc <= now)
                || (s.Status == SubscriptionStatus.GracePeriod && s.GraceEndsAtUtc <= now))
            .Select(s => s.ActivityId)
            .Distinct()
            .ToListAsync(cancellationToken);

        if (due.Count > 0)
        {
            // AR-23, Rules §13.1 (Security): every use of the filter bypass is recorded, once per run.
            audit.Record("Security.FilterBypass", nameof(SubscriptionJob), reason: $"{due.Count} Activities with a due subscription");
            await db.SaveChangesAsync(cancellationToken);
        }

        int graced = 0, expired = 0, skipped = 0;
        foreach (var activityId in due)
        {
            try
            {
                var (g, e) = await ProcessAsync(activityId, now, cancellationToken);
                graced += g;
                expired += e;
            }
            catch (DbUpdateConcurrencyException)
            {
                // Another run got there first: its result stands.
                skipped++;
            }
            finally
            {
                // The next Activity runs under another tenant; nothing tracked here may follow it.
                db.DiscardChanges();
            }
        }

        var archived = await ArchiveAsync(now, cancellationToken);
        return new SubscriptionJobResult(graced, expired, skipped, archived);
    }

    /// <summary>ACT-9: a cancelled Activity moves to Archived once its export window has closed. Nothing is deleted (ACT-10).</summary>
    private async Task<int> ArchiveAsync(DateTime now, CancellationToken cancellationToken)
    {
        var ids = await db.Set<Activity>()
            .Where(a => a.Status == ActivityStatus.Cancelled && a.ExportWindowEndsAtUtc <= now)
            .Select(a => a.Id)
            .ToListAsync(cancellationToken);

        var archived = 0;
        foreach (var id in ids)
        {
            try
            {
                using var _ = scope.BeginPlatform(id);
                var activity = await db.Set<Activity>().SingleAsync(a => a.Id == id, cancellationToken);
                if (activity.Archive(now).IsSuccess && activity.Status == ActivityStatus.Archived)
                {
                    audit.Record("Activity.Archived", nameof(Activity), id.ToString());
                    await db.SaveChangesAsync(cancellationToken);
                    archived++;
                }
            }
            catch (DbUpdateConcurrencyException)
            {
                // Another run archived it first.
            }
            finally
            {
                db.DiscardChanges();
            }
        }

        return archived;
    }

    private async Task<(int Graced, int Expired)> ProcessAsync(Guid activityId, DateTime now, CancellationToken cancellationToken)
    {
        using var _ = scope.BeginPlatform(activityId);
        var graced = 0;
        var expired = 0;

        var subscription = await db.Set<Subscription>()
            .SingleOrDefaultAsync(
                s => s.Status == SubscriptionStatus.Trial || s.Status == SubscriptionStatus.Active || s.Status == SubscriptionStatus.GracePeriod,
                cancellationToken);
        if (subscription is null)
        {
            return (0, 0);
        }

        if (subscription.Status is SubscriptionStatus.Trial or SubscriptionStatus.Active && subscription.EnterGrace(now).IsSuccess)
        {
            audit.Record("Subscription.GracePeriodStarted", nameof(Subscription), subscription.Id.ToString(), newValues: new { subscription.GraceEndsAtUtc });
            graced++;
        }

        if (subscription.Status == SubscriptionStatus.GracePeriod && subscription.Expire(now).IsSuccess)
        {
            audit.Record("Subscription.Expired", nameof(Subscription), subscription.Id.ToString());
            expired++;

            var activity = await db.Set<Activity>().SingleAsync(a => a.Id == activityId, cancellationToken);
            if (activity.Status == ActivityStatus.Active && activity.Suspend(Activity.SubscriptionExpiredReason).IsSuccess)
            {
                audit.Record("Activity.Suspended", nameof(Activity), activityId.ToString(), reason: Activity.SubscriptionExpiredReason);
            }
        }

        if (graced + expired > 0)
        {
            await db.SaveChangesAsync(cancellationToken);
        }

        return (graced, expired);
    }
}
