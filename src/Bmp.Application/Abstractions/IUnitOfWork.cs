namespace Bmp.Application.Abstractions;

/// <summary>What a handler may do to persist: save, nothing else (AR-25). The transaction belongs to the pipeline.</summary>
public interface IUnitOfWork
{
    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// Runs one command as one transaction (AR-25) under the retrying execution strategy (AR-27): a deadlock or
/// transient error replays the whole delegate, so it must not call external systems (use the outbox). A call made
/// inside an open transaction joins it instead of nesting.
/// </summary>
public interface ITransactionRunner
{
    Task<T> RunAsync<T>(Func<CancellationToken, Task<T>> work, CancellationToken cancellationToken = default);
}
