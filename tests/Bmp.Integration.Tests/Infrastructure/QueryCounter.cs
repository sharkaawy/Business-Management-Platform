using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Bmp.Integration.Tests.Infrastructure;

/// <summary>
/// Counts SQL commands a DbContext sends (R20). Create a context with it, run the code under test, then call
/// <see cref="AssertAtMost"/>. Use it on every list endpoint so an N+1 shows up as a failing test, not a slow page.
/// </summary>
internal sealed class QueryCounter : DbCommandInterceptor
{
    private readonly List<string> _commands = [];

    public int Count => _commands.Count;

    public IReadOnlyList<string> Commands => _commands;

    public void Reset() => _commands.Clear();

    public void AssertAtMost(int max)
    {
        if (Count > max)
        {
            throw new Xunit.Sdk.XunitException(
                $"Expected at most {max} SQL commands but {Count} ran:{Environment.NewLine}{string.Join(Environment.NewLine + "---" + Environment.NewLine, _commands)}");
        }
    }

    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
    {
        _commands.Add(command.CommandText);
        return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
    }

    public override InterceptionResult<DbDataReader> ReaderExecuting(
        DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
    {
        _commands.Add(command.CommandText);
        return base.ReaderExecuting(command, eventData, result);
    }

    public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        _commands.Add(command.CommandText);
        return base.NonQueryExecutingAsync(command, eventData, result, cancellationToken);
    }

    public override ValueTask<InterceptionResult<object>> ScalarExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<object> result, CancellationToken cancellationToken = default)
    {
        _commands.Add(command.CommandText);
        return base.ScalarExecutingAsync(command, eventData, result, cancellationToken);
    }
}
