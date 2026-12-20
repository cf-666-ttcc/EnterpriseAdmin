using EnterpriseAdmin.Api.Common.Models;
using EnterpriseAdmin.Api.Modules.Audit.Dtos;

namespace EnterpriseAdmin.Api.Modules.Audit.Application;

public sealed record LoginLogReadQuery(
    int Page,
    int PageSize,
    string? UserName,
    Guid? UserId,
    string? EventType,
    string? ClientIp,
    DateTime? FromUtc,
    DateTime? ToUtc);

public interface ILoginLogReader
{
    Task<PagedResult<LoginLogDto>> ListAsync(LoginLogReadQuery query, CancellationToken ct);
    Task<IReadOnlyList<LoginLogDto>> ListRecentForSummaryAsync(DateTime sinceUtc, CancellationToken ct);
    Task<PagedResult<LoginLogDto>> ListMineAsync(Guid userId, int page, int pageSize, DateTime sinceUtc, CancellationToken ct);
}
