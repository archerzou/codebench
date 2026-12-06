using Microsoft.EntityFrameworkCore;

namespace Web.Api.Common;

public sealed class PagedList<T>
{
    public IReadOnlyList<T> Items { get; init; } = [];

    public int Page { get; init; }

    public int PageSize { get; init; }

    public int TotalCount { get; init; }

    public bool HasNextPage => (long)Page * PageSize < TotalCount;

    public bool HasPreviousPage => Page > 1;

    public static async Task<PagedList<T>> CreateAsync(
        IQueryable<T> query,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(page, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(pageSize, 1);

        int totalCount = await query.CountAsync(cancellationToken);

        // (page - 1) * pageSize in long: in int, page=2147483647 wraps to a negative offset. A page past the last row
        // (or past int range, which no table here reaches) is simply empty.
        long offset = (page - 1L) * pageSize;
        List<T> items = offset >= totalCount
            ? []
            : await query
                .Skip((int)offset)
                .Take(pageSize)
                .ToListAsync(cancellationToken);

        return new PagedList<T>
        {
            Items = items,
            Page = page,
            PageSize = pageSize,
            TotalCount = totalCount
        };
    }
}
