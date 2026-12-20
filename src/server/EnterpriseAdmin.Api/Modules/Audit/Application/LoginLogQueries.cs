using EnterpriseAdmin.Api.Common.Authorization;
using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Common.Models;
using EnterpriseAdmin.Api.Modules.Audit.Dtos;

namespace EnterpriseAdmin.Api.Modules.Audit.Application;

public sealed class LoginLogQueries(ILoginLogReader reader, IAuthorizationScopeService authScope, TimeProvider clock)
{
    private static readonly HashSet<string> AllowedEventTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "LoginSuccess", "LoginFailure", "AccountLocked", "Logout", "SessionRevoked"
    };

    public async Task<PagedResult<LoginLogDto>> ListAsync(Guid viewerUserId, LoginLogFilters filters, CancellationToken ct)
    {
        await authScope.RequirePermissionAndScopeAsync(new PermissionScopeQuery(viewerUserId, AuditModule.Read), ct);
        var (fromUtc, toUtc) = NormalizeRange(filters.FromUtc, filters.ToUtc, clock.GetUtcNow().UtcDateTime);
        var eventType = NormalizeEventType(filters.EventType);
        var (page, pageSize) = PaginationHelper.Normalize(filters.Page, filters.PageSize);
        return await reader.ListAsync(new LoginLogReadQuery(
            page, pageSize, filters.UserName, filters.UserId, eventType, filters.ClientIp, fromUtc, toUtc), ct);
    }

    public async Task<LoginLogSummaryDto> GetSummaryAsync(Guid viewerUserId, CancellationToken ct)
    {
        await authScope.RequirePermissionAndScopeAsync(new PermissionScopeQuery(viewerUserId, AuditModule.Read), ct);
        var sinceUtc = clock.GetUtcNow().UtcDateTime.AddHours(-24);
        var recent = await reader.ListRecentForSummaryAsync(sinceUtc, ct);
        var successes = recent.Where(item => item.EventType == "LoginSuccess").ToList();
        var failures = recent.Where(item => item.EventType is "LoginFailure" or "AccountLocked").ToList();
        var failedIps = failures.Where(item => !string.IsNullOrWhiteSpace(item.ClientIp)).ToList();

        return new LoginLogSummaryDto(
            recent.Count(item => item.EventType == "LoginSuccess"),
            recent.Count(item => item.EventType == "LoginFailure"),
            recent.Count(item => item.EventType == "AccountLocked"),
            failedIps.Select(item => item.ClientIp!).Distinct(StringComparer.OrdinalIgnoreCase).Count(),
            Top(failedIps.Select(item => item.ClientIp!)),
            Top(failures.Where(item => !string.IsNullOrWhiteSpace(item.UserName)).Select(item => item.UserName)));
    }

    public Task<PagedResult<LoginLogDto>> ListMineAsync(Guid userId, LoginLogPageFilters filters, CancellationToken ct)
    {
        var (page, pageSize) = PaginationHelper.Normalize(filters.Page, filters.PageSize);
        return reader.ListMineAsync(userId, page, pageSize, clock.GetUtcNow().UtcDateTime.AddDays(-90), ct);
    }

    private static List<LoginLogTopItemDto> Top(IEnumerable<string> keys) => keys
        .GroupBy(key => key, StringComparer.OrdinalIgnoreCase)
        .Select(group => new LoginLogTopItemDto(group.Key, group.Count()))
        .OrderByDescending(item => item.Count)
        .ThenBy(item => item.Key, StringComparer.Ordinal)
        .Take(5)
        .ToList();

    private static string? NormalizeEventType(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var trimmed = value.Trim();
        if (!AllowedEventTypes.Contains(trimmed))
        {
            throw ApiException.BadRequest("LOGIN_LOG_INVALID_EVENT_TYPE", "无效的登录日志事件类型");
        }
        return AllowedEventTypes.First(type => string.Equals(type, trimmed, StringComparison.OrdinalIgnoreCase));
    }

    private static (DateTime? FromUtc, DateTime? ToUtc) NormalizeRange(DateTime? fromUtc, DateTime? toUtc, DateTime nowUtc)
    {
        DateTime? from = fromUtc.HasValue ? NormalizeToUtc(fromUtc.Value) : null;
        DateTime? to = toUtc.HasValue ? NormalizeToUtc(toUtc.Value) : null;
        if (from.HasValue && to.HasValue)
        {
            if (from.Value > to.Value) throw ApiException.BadRequest("AUDIT_INVALID_RANGE", "开始时间不能晚于结束时间");
            if ((to.Value - from.Value).TotalDays > 90) throw ApiException.BadRequest("AUDIT_RANGE_TOO_LARGE", "审计查询时间范围不能超过 90 天");
        }
        else if (from.HasValue && (nowUtc - from.Value).TotalDays > 90)
        {
            throw ApiException.BadRequest("AUDIT_RANGE_TOO_LARGE", "单侧时间范围不能早于 90 天前，请同时指定结束时间");
        }
        return (from, to);
    }

    private static DateTime NormalizeToUtc(DateTime value) => value.Kind switch
    {
        DateTimeKind.Utc => value,
        DateTimeKind.Local => value.ToUniversalTime(),
        _ => DateTime.SpecifyKind(value, DateTimeKind.Utc)
    };
}
