namespace EnterpriseAdmin.Api.Common.Models;

public sealed record PagedResult<T>(
    IReadOnlyList<T> Items,
    int Page,
    int PageSize,
    int Total);

public static class PaginationHelper
{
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
