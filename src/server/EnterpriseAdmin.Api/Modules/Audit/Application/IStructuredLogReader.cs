using EnterpriseAdmin.Api.Common.Models;
using EnterpriseAdmin.Api.Modules.Audit.Dtos;

namespace EnterpriseAdmin.Api.Modules.Audit.Application;

public sealed record ExceptionLogListFilters(
    int? Page = null,
    int? PageSize = null,
    string? Source = null,
    string? Severity = null,
    string? ExceptionType = null,
    string? Path = null,
    int? StatusCode = null,
    string? TraceId = null,
    DateTime? FromUtc = null,
    DateTime? ToUtc = null);

public sealed record ExceptionLogReadQuery(
    int Page,
    int PageSize,
    string? Source,
    string? Severity,
    string? ExceptionType,
    string? Path,
    int? StatusCode,
    string? TraceId,
    DateTime? FromUtc,
    DateTime? ToUtc);

public sealed record ExceptionLogListQuery(Guid ViewerUserId, ExceptionLogListFilters Filters);
public sealed record ExceptionLogDetailQuery(Guid ViewerUserId, Guid Id);

public sealed record DataDiffLogListFilters(
    int? Page = null,
    int? PageSize = null,
    string? EntityType = null,
    string? EntityId = null,
    string? Operation = null,
    string? ActorName = null,
    string? TraceId = null,
    DateTime? FromUtc = null,
    DateTime? ToUtc = null);

public sealed record DataDiffLogReadQuery(
    int Page,
    int PageSize,
    string? EntityType,
    string? EntityId,
    string? Operation,
    string? ActorName,
    string? TraceId,
    DateTime? FromUtc,
    DateTime? ToUtc);

public sealed record DataDiffLogListQuery(Guid ViewerUserId, DataDiffLogListFilters Filters);
public sealed record DataDiffLogDetailQuery(Guid ViewerUserId, Guid Id);

public sealed record RequestLogListFilters(
    int? Page = null,
    int? PageSize = null,
    string? Method = null,
    string? Path = null,
    string? StatusClass = null,
    bool? SlowOnly = null,
    string? ActorName = null,
    string? ClientIp = null,
    string? TraceId = null,
    DateTime? FromUtc = null,
    DateTime? ToUtc = null);

public sealed record RequestLogReadQuery(
    int Page,
    int PageSize,
    string? Method,
    string? Path,
    string? StatusClass,
    bool? SlowOnly,
    string? ActorName,
    string? ClientIp,
    string? TraceId,
    DateTime? FromUtc,
    DateTime? ToUtc);

public sealed record RequestLogListQuery(Guid ViewerUserId, RequestLogListFilters Filters);

public sealed record MessageLogListFilters(
    int? Page = null,
    int? PageSize = null,
    string? Channel = null,
    string? Status = null,
    string? Category = null,
    string? Keyword = null,
    string? TraceId = null,
    DateTime? FromUtc = null,
    DateTime? ToUtc = null);

public sealed record MessageLogReadQuery(
    int Page,
    int PageSize,
    string? Channel,
    string? Status,
    string? Category,
    string? Keyword,
    string? TraceId,
    DateTime? FromUtc,
    DateTime? ToUtc);

public sealed record MessageLogListQuery(Guid ViewerUserId, MessageLogListFilters Filters);

public sealed record EventLogListFilters(
    int? Page = null,
    int? PageSize = null,
    string? EventType = null,
    string? Direction = null,
    string? Status = null,
    string? EventName = null,
    string? SourceModule = null,
    string? TraceId = null,
    DateTime? FromUtc = null,
    DateTime? ToUtc = null);

public sealed record EventLogReadQuery(
    int Page,
    int PageSize,
    string? EventType,
    string? Direction,
    string? Status,
    string? EventName,
    string? SourceModule,
    string? TraceId,
    DateTime? FromUtc,
    DateTime? ToUtc);

public sealed record EventLogListQuery(Guid ViewerUserId, EventLogListFilters Filters);

public sealed record FileLogListFilters(
    int? Page = null,
    int? PageSize = null,
    string? Action = null,
    string? Outcome = null,
    string? FileName = null,
    string? Purpose = null,
    string? ActorName = null,
    string? TraceId = null,
    DateTime? FromUtc = null,
    DateTime? ToUtc = null);

public sealed record FileLogReadQuery(
    int Page,
    int PageSize,
    string? Action,
    string? Outcome,
    string? FileName,
    string? Purpose,
    string? ActorName,
    string? TraceId,
    DateTime? FromUtc,
    DateTime? ToUtc);

public sealed record FileLogListQuery(Guid ViewerUserId, FileLogListFilters Filters);

public sealed record TraceTimelineQuery(Guid ViewerUserId, string TraceId);
public sealed record TraceTimelineReadQuery(string NormalizedTraceId, int MaxPerCategory);

public interface IStructuredLogReader
{
    Task<PagedResult<ExceptionLogDto>> ListExceptionsAsync(ExceptionLogReadQuery q, CancellationToken ct);
    Task<ExceptionLogSummaryDto> GetExceptionSummaryAsync(DateTime sinceUtc, CancellationToken ct);
    Task<ExceptionLogDto?> FindExceptionByIdAsync(Guid id, CancellationToken ct);

    Task<PagedResult<DataDiffLogDto>> ListDiffsAsync(DataDiffLogReadQuery q, CancellationToken ct);
    Task<DataDiffLogDto?> FindDiffByIdAsync(Guid id, CancellationToken ct);

    Task<PagedResult<RequestLogDto>> ListRequestsAsync(RequestLogReadQuery q, CancellationToken ct);
    Task<RequestLogSummaryDto> GetRequestSummaryAsync(DateTime sinceUtc, CancellationToken ct);

    Task<PagedResult<MessageLogDto>> ListMessagesAsync(MessageLogReadQuery q, CancellationToken ct);
    Task<MessageLogSummaryDto> GetMessageSummaryAsync(DateTime sinceUtc, CancellationToken ct);

    Task<PagedResult<EventLogDto>> ListEventsAsync(EventLogReadQuery q, CancellationToken ct);
    Task<EventLogSummaryDto> GetEventSummaryAsync(DateTime sinceUtc, CancellationToken ct);

    Task<PagedResult<FileLogDto>> ListFilesAsync(FileLogReadQuery q, CancellationToken ct);
    Task<FileLogSummaryDto> GetFileSummaryAsync(DateTime sinceUtc, CancellationToken ct);

    Task<TraceTimelineDto> GetTraceTimelineAsync(TraceTimelineReadQuery query, CancellationToken ct);
}
