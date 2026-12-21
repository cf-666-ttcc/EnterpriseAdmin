using EnterpriseAdmin.Api.Common.Authorization;
using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Common.Models;
using EnterpriseAdmin.Api.Modules.Audit.Dtos;

namespace EnterpriseAdmin.Api.Modules.Audit.Application;

public sealed class StructuredLogQueries(
    IStructuredLogReader reader,
    IAuthorizationScopeService authScope,
    TimeProvider? clock = null)
{
    private const int MaxTimelineEntriesPerCategory = 50;
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;

    public async Task<PagedResult<ExceptionLogDto>> ListExceptionsAsync(
        ExceptionLogListQuery query,
        CancellationToken ct)
    {
        await RequireReadAsync(query.ViewerUserId, ct);
        var filters = query.Filters;
        var (fromUtc, toUtc) = NormalizeRange(filters.FromUtc, filters.ToUtc);
        var (page, pageSize) = PaginationHelper.Normalize(filters.Page, filters.PageSize);
        return await reader.ListExceptionsAsync(new ExceptionLogReadQuery(
            page, pageSize, filters.Source, filters.Severity, filters.ExceptionType, filters.Path,
            filters.StatusCode, filters.TraceId, fromUtc, toUtc), ct);
    }

    public async Task<ExceptionLogSummaryDto> GetExceptionSummaryAsync(Guid viewerUserId, CancellationToken ct)
    {
        await RequireReadAsync(viewerUserId, ct);
        return await reader.GetExceptionSummaryAsync(Since24HoursUtc(), ct);
    }

    public async Task<ExceptionLogDto> GetExceptionByIdAsync(ExceptionLogDetailQuery query, CancellationToken ct)
    {
        await RequireReadAsync(query.ViewerUserId, ct);
        return await reader.FindExceptionByIdAsync(query.Id, ct)
            ?? throw ApiException.NotFound("EXCEPTION_LOG_NOT_FOUND", "异常日志记录不存在");
    }

    public async Task<PagedResult<DataDiffLogDto>> ListDiffsAsync(
        DataDiffLogListQuery query,
        CancellationToken ct)
    {
        await RequireReadAsync(query.ViewerUserId, ct);
        var filters = query.Filters;
        var (fromUtc, toUtc) = NormalizeRange(filters.FromUtc, filters.ToUtc);
        var (page, pageSize) = PaginationHelper.Normalize(filters.Page, filters.PageSize);
        return await reader.ListDiffsAsync(new DataDiffLogReadQuery(
            page, pageSize, filters.EntityType, filters.EntityId, filters.Operation,
            filters.ActorName, filters.TraceId, fromUtc, toUtc), ct);
    }

    public async Task<DataDiffLogDto> GetDiffByIdAsync(DataDiffLogDetailQuery query, CancellationToken ct)
    {
        await RequireReadAsync(query.ViewerUserId, ct);
        return await reader.FindDiffByIdAsync(query.Id, ct)
            ?? throw ApiException.NotFound("DIFF_LOG_NOT_FOUND", "差异日志记录不存在");
    }

    public async Task<PagedResult<RequestLogDto>> ListRequestsAsync(
        RequestLogListQuery query,
        CancellationToken ct)
    {
        await RequireReadAsync(query.ViewerUserId, ct);
        var filters = query.Filters;
        var (fromUtc, toUtc) = NormalizeRange(filters.FromUtc, filters.ToUtc);
        var (page, pageSize) = PaginationHelper.Normalize(filters.Page, filters.PageSize);
        return await reader.ListRequestsAsync(new RequestLogReadQuery(
            page, pageSize, filters.Method, filters.Path, filters.StatusClass,
            filters.SlowOnly, filters.ActorName, filters.ClientIp, filters.TraceId,
            fromUtc, toUtc), ct);
    }

    public async Task<RequestLogSummaryDto> GetRequestSummaryAsync(Guid viewerUserId, CancellationToken ct)
    {
        await RequireReadAsync(viewerUserId, ct);
        return await reader.GetRequestSummaryAsync(Since24HoursUtc(), ct);
    }

    public async Task<PagedResult<MessageLogDto>> ListMessagesAsync(
        MessageLogListQuery query,
        CancellationToken ct)
    {
        await RequireReadAsync(query.ViewerUserId, ct);
        var filters = query.Filters;
        var (fromUtc, toUtc) = NormalizeRange(filters.FromUtc, filters.ToUtc);
        var (page, pageSize) = PaginationHelper.Normalize(filters.Page, filters.PageSize);
        return await reader.ListMessagesAsync(new MessageLogReadQuery(
            page, pageSize, filters.Channel, filters.Status, filters.Category,
            filters.Keyword, filters.TraceId, fromUtc, toUtc), ct);
    }

    public async Task<MessageLogSummaryDto> GetMessageSummaryAsync(Guid viewerUserId, CancellationToken ct)
    {
        await RequireReadAsync(viewerUserId, ct);
        return await reader.GetMessageSummaryAsync(Since24HoursUtc(), ct);
    }

    public async Task<PagedResult<EventLogDto>> ListEventsAsync(
        EventLogListQuery query,
        CancellationToken ct)
    {
        await RequireReadAsync(query.ViewerUserId, ct);
        var filters = query.Filters;
        var (fromUtc, toUtc) = NormalizeRange(filters.FromUtc, filters.ToUtc);
        var (page, pageSize) = PaginationHelper.Normalize(filters.Page, filters.PageSize);
        return await reader.ListEventsAsync(new EventLogReadQuery(
            page, pageSize, filters.EventType, filters.Direction, filters.Status,
            filters.EventName, filters.SourceModule, filters.TraceId, fromUtc, toUtc), ct);
    }

    public async Task<EventLogSummaryDto> GetEventSummaryAsync(Guid viewerUserId, CancellationToken ct)
    {
        await RequireReadAsync(viewerUserId, ct);
        return await reader.GetEventSummaryAsync(Since24HoursUtc(), ct);
    }

    public async Task<PagedResult<FileLogDto>> ListFilesAsync(
        FileLogListQuery query,
        CancellationToken ct)
    {
        await RequireReadAsync(query.ViewerUserId, ct);
        var filters = query.Filters;
        var (fromUtc, toUtc) = NormalizeRange(filters.FromUtc, filters.ToUtc);
        var (page, pageSize) = PaginationHelper.Normalize(filters.Page, filters.PageSize);
        return await reader.ListFilesAsync(new FileLogReadQuery(
            page, pageSize, filters.Action, filters.Outcome, filters.FileName,
            filters.Purpose, filters.ActorName, filters.TraceId, fromUtc, toUtc), ct);
    }

    public async Task<FileLogSummaryDto> GetFileSummaryAsync(Guid viewerUserId, CancellationToken ct)
    {
        await RequireReadAsync(viewerUserId, ct);
        return await reader.GetFileSummaryAsync(Since24HoursUtc(), ct);
    }

    public async Task<TraceTimelineDto> GetTraceTimelineAsync(
        TraceTimelineQuery query,
        CancellationToken ct)
    {
        await RequireReadAsync(query.ViewerUserId, ct);
        var normalized = query.TraceId?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(normalized) || normalized.Length > 128)
        {
            throw ApiException.BadRequest("TRACE_ID_INVALID", "TraceId 格式无效或超出长度限制");
        }

        return await reader.GetTraceTimelineAsync(
            new TraceTimelineReadQuery(normalized, MaxTimelineEntriesPerCategory), ct);
    }

    private Task<EffectiveDataScope> RequireReadAsync(Guid viewerUserId, CancellationToken ct) =>
        authScope.RequirePermissionAndScopeAsync(new PermissionScopeQuery(viewerUserId, AuditModule.Read), ct);

    private DateTime Since24HoursUtc() => _clock.GetUtcNow().UtcDateTime.AddHours(-24);

    private (DateTime? FromUtc, DateTime? ToUtc) NormalizeRange(DateTime? fromUtc, DateTime? toUtc)
    {
        var nowUtc = _clock.GetUtcNow().UtcDateTime;
        DateTime? from = fromUtc.HasValue ? NormalizeToUtc(fromUtc.Value) : null;
        DateTime? to = toUtc.HasValue ? NormalizeToUtc(toUtc.Value) : null;
        if (from.HasValue && to.HasValue)
        {
            if (from.Value > to.Value)
            {
                throw ApiException.BadRequest("AUDIT_INVALID_RANGE", "开始时间不能晚于结束时间");
            }

            if ((to.Value - from.Value).TotalDays > 90)
            {
                throw ApiException.BadRequest("AUDIT_RANGE_TOO_LARGE", "审计查询时间范围不能超过 90 天");
            }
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
