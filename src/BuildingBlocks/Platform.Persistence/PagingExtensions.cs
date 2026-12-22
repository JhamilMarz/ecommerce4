using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;

namespace Platform.Persistence;

/// <summary>Turns an ordered query into a <see cref="Page{T}"/>.</summary>
public static class PagingExtensions
{
    /// <summary>
    /// Counts <paramref name="query"/>, then reads one page of it projected with <paramref name="selector"/>. The
    /// order must be total (end with a unique column), or rows can repeat or go missing between pages.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="request"/> was not validated with <see cref="PageRequestRules"/>.
    /// </exception>
    public static async Task<Page<TItem>> ToPageAsync<TSource, TItem>(
        this IOrderedQueryable<TSource> query,
        IPageRequest request,
        Expression<Func<TSource, TItem>> selector,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(selector);
        var (page, pageSize) = (request.Page, request.PageSize);
        ArgumentOutOfRangeException.ThrowIfLessThan(page, PageRequest.DefaultPage, nameof(request));
        ArgumentOutOfRangeException.ThrowIfLessThan(pageSize, 1, nameof(request));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(pageSize, PageRequest.MaxPageSize, nameof(request));

        // An offset beyond int is past the end of any result whose total fits in int.
        var offset = (int)Math.Min((page - 1L) * pageSize, int.MaxValue);

        var total = await query.CountAsync(cancellationToken).ConfigureAwait(false);
        var items = await query
            .Skip(offset)
            .Take(pageSize)
            .Select(selector)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return new Page<TItem>(items, page, pageSize, total);
    }
}
