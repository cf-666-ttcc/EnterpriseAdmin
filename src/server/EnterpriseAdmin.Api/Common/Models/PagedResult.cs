using EnterpriseAdmin.Api.Common.Errors;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.Api.Common.Models;

public sealed record PagedResult<T>(
    IReadOnlyList<T> Items,
    int Page,
    int PageSize,
    int Total,
    string? NextCursor = null);

public static class SearchPattern
{
    public static string ContainsLiteral(string value) =>
        $"%{value.Replace("!", "!!").Replace("%", "!%").Replace("_", "!_")}%";
}

internal sealed record PageWindow<T>(IQueryable<T> Query, int Page, int Size, int Total)
{
    public PagedResult<TDto> Result<TDto>(List<TDto> items, Func<TDto, (DateTime Time, Guid Id)> key)
    {
        string? next = null;
        if (items.Count > Size)
        {
            items.RemoveAt(Size);
            var (time, id) = key(items[^1]);
            next = $"{time.Ticks:x16}{id:N}";
        }
        return new(items, Page, Size, Total, next);
    }
}

public static class PaginationHelper
{
    internal static async Task<PageWindow<T>> WindowAsync<T>(IQueryable<T> query, int page, int size, string? cursor, CancellationToken ct)
        where T : class
    {
        var offset = (page - 1) * size;
        var all = query;
        if (cursor is not null)
        {
            if (cursor.Length != 48 || !long.TryParse(cursor.AsSpan(0, 16), global::System.Globalization.NumberStyles.AllowHexSpecifier,
                global::System.Globalization.CultureInfo.InvariantCulture, out var ticks) || ticks < 0 || ticks > DateTime.MaxValue.Ticks
                || !Guid.TryParseExact(cursor.AsSpan(16), "N", out var id))
                throw ApiException.BadRequest("INVALID_CURSOR", "分页游标无效");
            var time = new DateTime(ticks, DateTimeKind.Utc);
            query = query.Where(x => EF.Property<DateTime>(x, "CreatedAtUtc") < time
                || (EF.Property<DateTime>(x, "CreatedAtUtc") == time && EF.Property<Guid>(x, "Id").CompareTo(id) < 0));
            offset = 0;
        }
        var rows = query.OrderByDescending(x => EF.Property<DateTime>(x, "CreatedAtUtc"))
            .ThenByDescending(x => EF.Property<Guid>(x, "Id")).Skip(offset).Take(size + 1);
        return new(rows, page, size, await all.CountAsync(ct));
    }

    public const int DefaultPage = 1;
    public const int MaxPage = 100_000;
    public const int DefaultPageSize = 20;
    public const int MaxPageSize = 100;

    public static (int Page, int PageSize) Normalize(int? page, int? pageSize)
    {
        var normalizedPage = page is > 0 ? Math.Min(page.Value, MaxPage) : DefaultPage;
        var normalizedSize = pageSize is > 0 ? Math.Min(pageSize.Value, MaxPageSize) : DefaultPageSize;
        return (normalizedPage, normalizedSize);
    }
}
