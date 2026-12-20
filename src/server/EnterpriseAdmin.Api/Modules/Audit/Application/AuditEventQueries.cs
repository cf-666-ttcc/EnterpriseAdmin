using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Common.Models;
using EnterpriseAdmin.Api.Common.Authorization;
using EnterpriseAdmin.Api.Modules.Audit;
using EnterpriseAdmin.Api.Modules.Audit.Contracts;

namespace EnterpriseAdmin.Api.Modules.Audit.Application;

public sealed class AuditEventQueries(
    IAuditEventReader reader,
    IAuthorizationScopeService authScope,
    TimeProvider clock)
{
    public async Task<PagedResult<AuditEventDto>> ListAsync(AuditEventListQuery query, CancellationToken ct)
    {
        await authScope.RequirePermissionAndScopeAsync(
            new PermissionScopeQuery(query.ViewerUserId, AuditModule.Read), ct);

        var filters = query.Filters;
        var (normalizedFrom, normalizedTo) = NormalizeRange(filters.FromUtc, filters.ToUtc, clock.GetUtcNow().UtcDateTime);
        var (page, pageSize) = PaginationHelper.Normalize(filters.Page, filters.PageSize);
        return await reader.ListAsync(new AuditEventReadQuery(
            page,
            pageSize,
            filters.Action,
            filters.TraceId,
            normalizedFrom,
            normalizedTo,
            filters.Cursor,
            filters.ActorId,
            filters.ActorName,
            filters.ResourceType,
            filters.ResourceId,
            NormalizeOutcome(filters.Outcome),
            filters.ClientIp), ct);
    }

    public async Task<AuditEventExportFilters> PrepareExportAsync(
        Guid viewerUserId,
        AuditEventExportFilters filters,
        CancellationToken ct)
    {
        await authScope.RequirePermissionAndScopeAsync(
            new PermissionScopeQuery(viewerUserId, AuditModule.Read), ct);
        var (fromUtc, toUtc) = NormalizeRange(
            filters.FromUtc,
            filters.ToUtc,
            clock.GetUtcNow().UtcDateTime,
            defaultLast30DaysIfEmpty: true);
        return filters with
        {
            FromUtc = fromUtc,
            ToUtc = toUtc,
            Outcome = NormalizeOutcome(filters.Outcome)
        };
    }

    public async Task<IAsyncEnumerable<AuditEventDto>> StreamForExportAsync(
        AuditEventExportQuery query,
        CancellationToken ct)
    {
        var filters = await PrepareExportAsync(query.ViewerUserId, query.Filters, ct);
        return reader.ExportAsync(new AuditEventReadQuery(
            1,
            query.MaxRows + 1,
            filters.Action,
            filters.TraceId,
            filters.FromUtc,
            filters.ToUtc,
            null,
            filters.ActorId,
            filters.ActorName,
            filters.ResourceType,
            filters.ResourceId,
            filters.Outcome,
            filters.ClientIp), query.MaxRows + 1, ct);
    }

    public async Task<AuditEventDto> GetByIdAsync(AuditEventByIdQuery query, CancellationToken ct)
    {
        await authScope.RequirePermissionAndScopeAsync(
            new PermissionScopeQuery(query.ViewerUserId, AuditModule.Read), ct);

        var auditEvent = await reader.GetByIdAsync(query.EventId, ct)
            ?? throw ApiException.NotFound("AUDIT_EVENT_NOT_FOUND", "审计记录不存在");

        return auditEvent;
    }

    private static DateTime NormalizeToUtc(DateTime value) => value.Kind switch
    {
        DateTimeKind.Utc => value,
        DateTimeKind.Local => value.ToUniversalTime(),
        _ => DateTime.SpecifyKind(value, DateTimeKind.Utc)
    };

    private static (DateTime? FromUtc, DateTime? ToUtc) NormalizeRange(
        DateTime? fromUtc,
        DateTime? toUtc,
        DateTime utcNow,
        bool defaultLast30DaysIfEmpty = false)
    {
        DateTime? normalizedFrom = fromUtc.HasValue ? NormalizeToUtc(fromUtc.Value) : null;
        DateTime? normalizedTo = toUtc.HasValue ? NormalizeToUtc(toUtc.Value) : null;
        if (defaultLast30DaysIfEmpty && !normalizedFrom.HasValue && !normalizedTo.HasValue)
        {
            return (utcNow.AddDays(-30), utcNow);
        }

        if (normalizedFrom.HasValue && normalizedTo.HasValue)
        {
            if (normalizedFrom.Value > normalizedTo.Value)
            {
                throw ApiException.BadRequest("AUDIT_INVALID_RANGE", "开始时间不能晚于结束时间");
            }

            if ((normalizedTo.Value - normalizedFrom.Value).TotalDays > 90)
            {
                throw ApiException.BadRequest("AUDIT_RANGE_TOO_LARGE", "审计查询时间范围不能超过 90 天");
            }
        }
        else if (normalizedFrom.HasValue && (utcNow - normalizedFrom.Value).TotalDays > 90)
        {
            throw ApiException.BadRequest("AUDIT_RANGE_TOO_LARGE", "单侧时间范围不能早于 90 天前，请同时指定结束时间");
        }

        return (normalizedFrom, normalizedTo);
    }

    private static string? NormalizeOutcome(string? outcome)
    {
        if (string.IsNullOrWhiteSpace(outcome)) return null;
        return outcome.Trim().ToUpperInvariant() switch
        {
            "SUCCESS" => "Success",
            "FAILURE" => "Failure",
            "DENIED" => "Denied",
            _ => throw ApiException.BadRequest("AUDIT_INVALID_OUTCOME", "无效的结果状态，仅支持 Success、Failure 或 Denied")
        };
    }
}
