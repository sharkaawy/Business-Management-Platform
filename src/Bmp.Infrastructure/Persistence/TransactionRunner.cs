using Bmp.Application.Abstractions;
using Bmp.Infrastructure.Auditing;
using Microsoft.EntityFrameworkCore;

namespace Bmp.Infrastructure.Persistence;

/// <summary>AR-25, AR-27: the retrying execution strategy wraps the transaction and replays the whole delegate.</summary>
internal sealed class TransactionRunner(AppDbContext db, AuditBuffer audit) : ITransactionRunner
{
    public async Task<T> RunAsync<T>(Func<CancellationToken, Task<T>> work, Func<T, bool>? commitWhen = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(work);

        if (db.Database.CurrentTransaction is not null)
        {
            return await work(cancellationToken);
        }

        var attempts = 0;
        return await db.Database.CreateExecutionStrategy().ExecuteAsync(async ct =>
        {
            if (attempts++ > 0)
            {
                // A failed attempt leaves tracked entities and audit entries behind; the replay builds them again.
                db.ChangeTracker.Clear();
                audit.Clear();
            }

            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            var result = await work(ct);
            if (commitWhen is null || commitWhen(result))
            {
                await transaction.CommitAsync(ct);
            }
            else
            {
                await transaction.RollbackAsync(ct);
            }

            return result;
        }, cancellationToken);
    }
}
