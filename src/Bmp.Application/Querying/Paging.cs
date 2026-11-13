using Microsoft.EntityFrameworkCore;

namespace Bmp.Application.Querying;

/// <summary>1-based page request. Out-of-range values are clamped, never rejected, so a list always answers.</summary>
public sealed record PageRequest
{
    public const int DefaultPageSize = 25;
    public const int MaxPageSize = 100;

    public PageRequest(int page = 1, int pageSize = DefaultPageSize)
    {
        Page = Math.Max(page, 1);
        PageSize = pageSize < 1 ? DefaultPageSize : Math.Min(pageSize, MaxPageSize);
    }

    public int Page { get; }

    public int PageSize { get; }

    public int Skip => (Page - 1) * PageSize;
}

public sealed record PagedResult<T>(IReadOnlyList<T> Items, int Page, int PageSize, int TotalCount)
{
    public int TotalPages => TotalCount == 0 ? 0 : (int)Math.Ceiling(TotalCount / (double)PageSize);

    public bool HasNext => Page < TotalPages;
}

public static class PagingExtensions
{
    /// <summary>
    /// Two queries: a count and one page. The source must already be ordered, because paging an unordered query
    /// returns arbitrary, unstable pages. Project to a DTO before calling (AR-17).
    /// </summary>
    public static async Task<PagedResult<T>> ToPagedAsync<T>(
        this IOrderedQueryable<T> source,
        PageRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(request);

        var total = await source.CountAsync(cancellationToken);
        var items = total == 0
            ? []
            : await source.Skip(request.Skip).Take(request.PageSize).ToListAsync(cancellationToken);
        return new PagedResult<T>(items, request.Page, request.PageSize, total);
    }

    /// <summary>
    /// Orders on the entity, projects after paging. Use this when the DTO is built with a constructor, which EF cannot
    /// order by: <c>db.Set&lt;A&gt;().OrderBy(a =&gt; a.Name).ToPagedAsync(a =&gt; new Dto(a.Name), request)</c>.
    /// </summary>
    public static async Task<PagedResult<TResult>> ToPagedAsync<TSource, TResult>(
        this IOrderedQueryable<TSource> source,
        System.Linq.Expressions.Expression<Func<TSource, TResult>> projection,
        PageRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(projection);
        ArgumentNullException.ThrowIfNull(request);

        var total = await source.CountAsync(cancellationToken);
        var items = total == 0
            ? []
            : await source.Skip(request.Skip).Take(request.PageSize).Select(projection).ToListAsync(cancellationToken);
        return new PagedResult<TResult>(items, request.Page, request.PageSize, total);
    }
}

/// <summary>
/// One page of a list that is still an <see cref="IReadOnlyList{T}"/>, so a list handler keeps its signature. It carries what the page needs
/// (B-19): the page, its size and how many rows the whole list has. A handler returns one only when its query asked for a page.
/// </summary>
public sealed class PagedList<T>(IReadOnlyList<T> items, int page, int pageSize, int totalCount) : IReadOnlyList<T>
{
    public int Page { get; } = page;

    public int PageSize { get; } = pageSize;

    public int TotalCount { get; } = totalCount;

    public int Count => items.Count;

    public T this[int index] => items[index];

    public IEnumerator<T> GetEnumerator() => items.GetEnumerator();

    System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
}

/// <summary>
/// The rows a list query read and, when it asked for a page, which page of how many. <see cref="Map{TOut}"/> turns them into the list's view rows
/// and keeps the paging, so a handler reads its rows once and shapes them once whether or not it was paged.
/// </summary>
public sealed class Slice<T>(IReadOnlyList<T> rows, PageRequest? page, int total)
{
    public IReadOnlyList<T> Rows { get; } = rows;

    /// <summary>The same paging around rows a handler shaped in one batch (when the view rows need lookups for the whole page).</summary>
    public IReadOnlyList<TOut> Wrap<TOut>(IReadOnlyList<TOut> shaped) =>
        page is null ? shaped : new PagedList<TOut>(shaped, page.Page, page.PageSize, total);

    public IReadOnlyList<TOut> Map<TOut>(Func<T, TOut> shape)
    {
        ArgumentNullException.ThrowIfNull(shape);
        var mapped = new List<TOut>(Rows.Count);
        foreach (var row in Rows)
        {
            mapped.Add(shape(row));
        }

        return page is null ? mapped : new PagedList<TOut>(mapped, page.Page, page.PageSize, total);
    }
}

public static class SlicingExtensions
{
    /// <summary>
    /// Everything when <paramref name="page"/> is null, otherwise a count and one page, both in SQL. The source must be ordered, and the order must be
    /// total (end it with the id), or pages overlap and skip rows.
    /// </summary>
    public static async Task<Slice<T>> SliceAsync<T>(this IOrderedQueryable<T> source, PageRequest? page, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (page is null)
        {
            var all = await source.ToListAsync(cancellationToken);
            return new Slice<T>(all, null, all.Count);
        }

        var total = await source.CountAsync(cancellationToken);
        var rows = total == 0 ? [] : await source.Skip(page.Skip).Take(page.PageSize).ToListAsync(cancellationToken);
        return new Slice<T>(rows, page, total);
    }

    /// <summary>The same, projecting after the page is cut so only the page's columns are read. Order on the entity, project to anything.</summary>
    public static async Task<Slice<TResult>> SliceAsync<TSource, TResult>(
        this IOrderedQueryable<TSource> source,
        System.Linq.Expressions.Expression<Func<TSource, TResult>> projection,
        PageRequest? page,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(projection);
        if (page is null)
        {
            var all = await source.Select(projection).ToListAsync(cancellationToken);
            return new Slice<TResult>(all, null, all.Count);
        }

        var total = await source.CountAsync(cancellationToken);
        var rows = total == 0 ? [] : await source.Skip(page.Skip).Take(page.PageSize).Select(projection).ToListAsync(cancellationToken);
        return new Slice<TResult>(rows, page, total);
    }
}
