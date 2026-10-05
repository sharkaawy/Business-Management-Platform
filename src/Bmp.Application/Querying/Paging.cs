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
