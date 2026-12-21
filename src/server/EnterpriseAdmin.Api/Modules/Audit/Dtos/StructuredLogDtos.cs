namespace EnterpriseAdmin.Api.Modules.Audit.Dtos;

public sealed record LogTopCountDto(string Key, int Count);

public sealed record ExceptionLogDto(
    Guid Id,
    string TraceId,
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
    string? ClientIp,
    string? UserAgent,
    DateTime CreatedAtUtc);

public sealed record ExceptionLogSummaryDto(
    int Total24h,
    int ServerError5xxCount,
    int BackgroundFailureCount,
    int UniqueExceptionTypeCount,
    IReadOnlyList<LogTopCountDto> TopExceptionTypes,
    IReadOnlyList<LogTopCountDto> TopPaths);

public sealed record DataDiffFieldDto(
    string Field,
    string? Before,
    string? After);

public sealed record DataDiffLogDto(
    Guid Id,
    string EntityType,
    string TableName,
    string EntityId,
    string Operation,
    int ChangedFieldCount,
    string ChangesJson,
    Guid? ActorId,
    string? ActorName,
    string? ClientIp,
    string TraceId,
    DateTime CreatedAtUtc);

public sealed record RequestLogDto(
    Guid Id,
    string TraceId,
    string HttpMethod,
    string RequestPath,
    string? RouteTemplate,
    string? QueryString,
    int StatusCode,
    long DurationMs,
    bool IsSlow,
    long? RequestBytes,
    long? ResponseBytes,
    Guid? ActorId,
    string? ActorName,
    string? ClientIp,
    string? Browser,
    string? OperatingSystem,
    DateTime CreatedAtUtc);

public sealed record RequestLogSummaryDto(
    int Total24h,
    int SlowCount,
    int ClientError4xxCount,
    int ServerError5xxCount,
    long AvgDurationMs,
    IReadOnlyList<LogTopCountDto> TopSlowRoutes);

public sealed record MessageLogDto(
    Guid Id,
    string Channel,
    string Category,
    string? EventKey,
    string Title,
    Guid? RecipientId,
    string? RecipientName,
    string? RecipientTarget,
    string Status,
    string? ErrorMessage,
    string? ReferenceType,
    string? ReferenceId,
    string TraceId,
    DateTime CreatedAtUtc);

public sealed record MessageLogSummaryDto(
    int Total24h,
    int SentCount,
    int FailedCount,
    int WithdrawnCount,
    IReadOnlyList<LogTopCountDto> ByChannel);

public sealed record EventLogDto(
    Guid Id,
    string EventType,
    string EventName,
    string Direction,
    string? SourceModule,
    string? HandlerName,
    string Status,
    long? DurationMs,
    int RetryCount,
    string? PayloadJson,
    string? ErrorMessage,
    string? CorrelationId,
    string TraceId,
    DateTime CreatedAtUtc);

public sealed record EventLogSummaryDto(
    int Total24h,
    int SucceededCount,
    int FailedCount,
    int IntegrationEventCount,
    int JobEventCount);

public sealed record FileLogDto(
    Guid Id,
    Guid? FileId,
    string OriginalFileName,
    string? ContentType,
    long SizeBytes,
    string? Purpose,
    string Action,
    string Outcome,
    string? FailureCode,
    long? DurationMs,
    Guid? ActorId,
    string? ActorName,
    string? ClientIp,
    string TraceId,
    DateTime CreatedAtUtc);

public sealed record FileLogSummaryDto(
    int Total24h,
    int UploadCount,
    int DownloadCount,
    int PreviewCount,
    int FailedCount,
    long TotalBytes24h);

public sealed record TraceTimelineEntryDto(
    string Category,
    Guid Id,
    string Title,
    string Status,
    string? ActorName,
    string? Summary,
    long? DurationMs,
    DateTime CreatedAtUtc);

public sealed record TraceTimelineDto(
    string TraceId,
    int TotalCount,
    IReadOnlyDictionary<string, int> CountsByCategory,
    IReadOnlyList<TraceTimelineEntryDto> Entries);
