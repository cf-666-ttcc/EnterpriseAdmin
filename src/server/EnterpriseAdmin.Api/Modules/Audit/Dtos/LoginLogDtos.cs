namespace EnterpriseAdmin.Api.Modules.Audit.Dtos;

public sealed record ExportAuditEventsRequest(
    string? Action = null,
    string? TraceId = null,
    Guid? ActorId = null,
    string? ActorName = null,
    string? ResourceType = null,
    string? ResourceId = null,
    string? Outcome = null,
    string? ClientIp = null,
    DateTime? FromUtc = null,
    DateTime? ToUtc = null);

public sealed record LoginLogDto(
    Guid Id,
    Guid? UserId,
    string UserName,
    string? DisplayName,
    string EventType,
    string? FailureCode,
    string? ClientIp,
    string? Browser,
    string? OperatingSystem,
    Guid? SessionId,
    string TraceId,
    DateTime CreatedAtUtc);

public sealed record LoginLogTopItemDto(
    string Key,
    int Count);

public sealed record LoginLogSummaryDto(
    int SuccessCount,
    int FailureCount,
    int LockedCount,
    int UniqueFailedIpCount,
    IReadOnlyList<LoginLogTopItemDto> TopFailedIps,
    IReadOnlyList<LoginLogTopItemDto> TopFailedUsers);

public sealed record LoginLogFilters(
    int? Page = null,
    int? PageSize = null,
    string? UserName = null,
    Guid? UserId = null,
    string? EventType = null,
    string? ClientIp = null,
    DateTime? FromUtc = null,
    DateTime? ToUtc = null);

public sealed record LoginLogPageFilters(int? Page = null, int? PageSize = null);
