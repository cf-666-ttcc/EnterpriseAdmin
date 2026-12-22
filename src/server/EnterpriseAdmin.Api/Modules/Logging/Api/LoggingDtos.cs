namespace EnterpriseAdmin.Api.Modules.Logging.Api;

// ── Query Requests ──────────────────────────────────────────────────────────────────────

public sealed record AccessLogListRequest(
    string? Method = null,
    string? Path = null,
    int? StatusCode = null,
    bool? IsSlow = null,
    Guid? ActorId = null,
    Guid? SessionId = null,
    string? ClientIp = null,
    string? TraceId = null,
    DateTime? FromUtc = null,
    DateTime? ToUtc = null,
    int? Page = null,
    int? PageSize = null,
    string? Cursor = null);

public sealed record OperationLogListRequest(
    string? Action = null,
    string? ModuleKey = null,
    string? TraceId = null,
    Guid? ActorId = null,
    string? ActorName = null,
    string? ResourceType = null,
    string? ResourceId = null,
    string? Outcome = null,
    string? ClientIp = null,
    Guid? SessionId = null,
    string? Keyword = null,
    DateTime? FromUtc = null,
    DateTime? ToUtc = null,
    int? Page = null,
    int? PageSize = null,
    string? Cursor = null);

public sealed record OperationLogExportRequest(
    string? Action = null,
    string? ModuleKey = null,
    string? TraceId = null,
    Guid? ActorId = null,
    string? ActorName = null,
    string? ResourceType = null,
    string? ResourceId = null,
    string? Outcome = null,
    string? ClientIp = null,
    DateTime? FromUtc = null,
    DateTime? ToUtc = null);

public sealed record AuthLogListRequest(
    string? UserName = null,
    string? EventType = null,
    bool? IsSuccess = null,
    Guid? ActorId = null,
    Guid? SessionId = null,
    string? ClientIp = null,
    string? TraceId = null,
    DateTime? FromUtc = null,
    DateTime? ToUtc = null,
    int? Page = null,
    int? PageSize = null,
    string? Cursor = null);

public sealed record ExceptionLogListRequest(
    string? Source = null,
    string? Severity = null,
    string? ExceptionType = null,
    string? Keyword = null,
    string? TraceId = null,
    Guid? ActorId = null,
    string? ClientIp = null,
    DateTime? FromUtc = null,
    DateTime? ToUtc = null,
    int? Page = null,
    int? PageSize = null,
    string? Cursor = null);

public sealed record DataChangeLogListRequest(
    string? EntityType = null,
    string? TableName = null,
    string? EntityId = null,
    string? Operation = null,
    string? TraceId = null,
    Guid? ActorId = null,
    string? ClientIp = null,
    DateTime? FromUtc = null,
    DateTime? ToUtc = null,
    int? Page = null,
    int? PageSize = null,
    string? Cursor = null);

public sealed record FieldChangeLogListRequest(
    Guid? ChangeLogId = null,
    string? EntityType = null,
    string? EntityId = null,
    string? FieldName = null,
    string? Operation = null,
    string? TraceId = null,
    Guid? ActorId = null,
    DateTime? FromUtc = null,
    DateTime? ToUtc = null,
    int? Page = null,
    int? PageSize = null,
    string? Cursor = null);

public sealed record PermissionChangeLogListRequest(
    string? ChangeCategory = null,
    string? Operation = null,
    string? TargetType = null,
    string? TargetId = null,
    string? PermissionCode = null,
    string? TraceId = null,
    Guid? ActorId = null,
    DateTime? FromUtc = null,
    DateTime? ToUtc = null,
    int? Page = null,
    int? PageSize = null,
    string? Cursor = null);

public sealed record PolicyHitLogListRequest(
    string? PolicyType = null,
    string? Decision = null,
    string? DataScopeType = null,
    string? PolicyName = null,
    string? TraceId = null,
    Guid? ActorId = null,
    string? ClientIp = null,
    DateTime? FromUtc = null,
    DateTime? ToUtc = null,
    int? Page = null,
    int? PageSize = null,
    string? Cursor = null);

public sealed record OutboundHttpLogListRequest(
    string? ClientName = null,
    string? TargetHost = null,
    int? StatusCode = null,
    bool? IsSuccess = null,
    string? TraceId = null,
    Guid? ActorId = null,
    DateTime? FromUtc = null,
    DateTime? ToUtc = null,
    int? Page = null,
    int? PageSize = null,
    string? Cursor = null);

public sealed record SystemEventLogListRequest(
    string? EventCategory = null,
    string? EventName = null,
    string? Direction = null,
    string? Status = null,
    string? Keyword = null,
    string? TraceId = null,
    Guid? ActorId = null,
    DateTime? FromUtc = null,
    DateTime? ToUtc = null,
    int? Page = null,
    int? PageSize = null,
    string? Cursor = null);

public sealed record LogCorrelationRequest(
    string? TraceId = null,
    Guid? UserId = null,
    Guid? SessionId = null,
    string? ClientIp = null,
    DateTime? FromUtc = null,
    DateTime? ToUtc = null,
    int? Limit = null);

// ── Response DTOs ───────────────────────────────────────────────────────────────────────

public sealed record AccessLogDto(
    Guid Id,
    string TraceId,
    string? SpanId,
    string HttpMethod,
    string RequestPath,
    string? RouteTemplate,
    string? QueryString,
    int StatusCode,
    long DurationMs,
    bool IsSlow,
    long? RequestBytes,
    long? ResponseBytes,
    string? Referer,
    Guid? ActorId,
    string? ActorName,
    Guid? SessionId,
    string? ClientIp,
    string? IpLocation,
    string? UserAgent,
    string? Browser,
    string? OperatingSystem,
    string? DeviceType,
    DateTime CreatedAtUtc);

public sealed record OperationLogDto(
    Guid Id,
    string TraceId,
    string? SpanId,
    string Action,
    string TitleKey,
    string LocalizedTitle,
    string ModuleKey,
    string ResourceType,
    string? ResourceId,
    string HttpMethod,
    string RequestPath,
    int StatusCode,
    long DurationMs,
    string Outcome,
    string? FailureCode,
    string? RequestSummary,
    Guid? ActorId,
    string? ActorName,
    Guid? SessionId,
    string? ClientIp,
    string? IpLocation,
    string? UserAgent,
    string? Browser,
    string? OperatingSystem,
    string? DeviceType,
    DateTime CreatedAtUtc);

public sealed record AuthLogDto(
    Guid Id,
    string TraceId,
    Guid? ActorId,
    string UserName,
    string? DisplayName,
    string EventType,
    bool IsSuccess,
    string? FailureCode,
    string? Reason,
    Guid? SessionId,
    string? ClientIp,
    string? IpLocation,
    string? UserAgent,
    string? Browser,
    string? OperatingSystem,
    string? DeviceType,
    DateTime CreatedAtUtc);

public sealed record ExceptionLogDto(
    Guid Id,
    string TraceId,
    string? SpanId,
    string Source,
    string Severity,
    string? HttpMethod,
    string? RequestPath,
    string? QueryString,
    int? StatusCode,
    string? ErrorCode,
    string ExceptionType,
    string Message,
    string? StackTrace,
    Guid? ActorId,
    string? ActorName,
    Guid? SessionId,
    string? ClientIp,
    string? IpLocation,
    string? UserAgent,
    DateTime CreatedAtUtc);

public sealed record DataChangeLogDto(
    Guid Id,
    string TraceId,
    string EntityType,
    string TableName,
    string EntityId,
    string Operation,
    int ChangedFieldCount,
    string SummaryJson,
    Guid? ActorId,
    string? ActorName,
    Guid? SessionId,
    string? ClientIp,
    DateTime CreatedAtUtc);

public sealed record FieldChangeLogDto(
    Guid Id,
    Guid ChangeLogId,
    string TraceId,
    string EntityType,
    string TableName,
    string EntityId,
    string Operation,
    string FieldName,
    string? FieldDisplayName,
    string? BeforeValue,
    string? AfterValue,
    Guid? ActorId,
    string? ActorName,
    Guid? SessionId,
    string? ClientIp,
    DateTime CreatedAtUtc);

public sealed record PermissionChangeLogDto(
    Guid Id,
    string TraceId,
    string ChangeCategory,
    string Operation,
    string TargetType,
    string TargetId,
    string? TargetName,
    string? PermissionCode,
    string? ScopeBefore,
    string? ScopeAfter,
    string? BeforeJson,
    string? AfterJson,
    Guid? ActorId,
    string? ActorName,
    Guid? SessionId,
    string? ClientIp,
    DateTime CreatedAtUtc);

public sealed record PolicyHitLogDto(
    Guid Id,
    string TraceId,
    string PolicyType,
    string PolicyName,
    string? RequiredPermissions,
    string? MatchedPermission,
    string? DataScopeType,
    int? AllowedDepartmentCount,
    bool? IncludeSelf,
    string Decision,
    string? DenyReasonCode,
    string? HttpMethod,
    string? RequestPath,
    string? ResourceType,
    string? ResourceId,
    Guid? ActorId,
    string? ActorName,
    Guid? SessionId,
    string? ClientIp,
    DateTime CreatedAtUtc);

public sealed record OutboundHttpLogDto(
    Guid Id,
    string TraceId,
    string? SpanId,
    string ClientName,
    string HttpMethod,
    string TargetUrl,
    string TargetHost,
    int? StatusCode,
    bool IsSuccess,
    long DurationMs,
    string? RequestHeadersSummary,
    string? RequestBodySummary,
    string? ResponseBodySummary,
    string? ErrorType,
    string? ErrorMessage,
    Guid? ActorId,
    string? ActorName,
    Guid? SessionId,
    string? ClientIp,
    DateTime CreatedAtUtc);

public sealed record SystemEventLogDto(
    Guid Id,
    string TraceId,
    string? SpanId,
    string EventCategory,
    string EventName,
    string Direction,
    string Status,
    long? DurationMs,
    string? Target,
    string? Summary,
    string? ErrorCode,
    string? ErrorMessage,
    Guid? ActorId,
    string? ActorName,
    Guid? SessionId,
    string? ClientIp,
    DateTime CreatedAtUtc);

public sealed record LogExportJobAcceptedDto(Guid JobId);

// ── Correlation Timeline + Flow Graph DTOs ──────────────────────────────────────────────

public sealed record CorrelationSummaryDto(
    int TotalEvents,
    int ErrorEvents,
    int DistinctTraceCount,
    int DistinctUserCount,
    int DistinctSessionCount,
    int DistinctIpCount,
    DateTime? FirstEventUtc,
    DateTime? LastEventUtc,
    IReadOnlyDictionary<string, int> CategoryCounts);

public sealed record CorrelationTimelineItemDto(
    Guid Id,
    string Category,
    DateTime TimestampUtc,
    string Title,
    string Summary,
    string Status,
    string Severity,
    long? DurationMs,
    string TraceId,
    Guid? ActorId,
    string? ActorName,
    Guid? SessionId,
    string? ClientIp,
    string? IpLocation,
    string? DeviceSummary,
    object? Detail);

public sealed record CorrelationFlowNodeDto(
    string Id,
    string Label,
    string Kind,
    int Layer,
    int EventCount,
    int ErrorCount);

public sealed record CorrelationFlowEdgeDto(
    string Id,
    string Source,
    string Target,
    string Label,
    int Count,
    int ErrorCount,
    long? AvgDurationMs);

public sealed record CorrelationFlowGraphDto(
    IReadOnlyList<CorrelationFlowNodeDto> Nodes,
    IReadOnlyList<CorrelationFlowEdgeDto> Edges);

public sealed record LogCorrelationResultDto(
    string? TraceId,
    Guid? UserId,
    Guid? SessionId,
    string? ClientIp,
    DateTime FromUtc,
    DateTime ToUtc,
    CorrelationSummaryDto Summary,
    IReadOnlyList<CorrelationTimelineItemDto> Timeline,
    CorrelationFlowGraphDto FlowGraph);
