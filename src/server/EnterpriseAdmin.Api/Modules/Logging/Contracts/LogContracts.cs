using EnterpriseAdmin.Api.Common.Models;

namespace EnterpriseAdmin.Api.Modules.Logging.Contracts;

/// <summary>
/// Marker contract for all structured log events flowing through the extensible Logging pipeline.
/// Mutable context/redaction properties allow enrichers and redactors to operate uniformly without
/// exposing persistence entities across module boundaries.
/// </summary>
public interface ILogEvent
{
    Guid Id { get; }
    string Category { get; }
    string TraceId { get; set; }
    string? SpanId { get; set; }
    Guid? ActorId { get; set; }
    string? ActorName { get; set; }
    Guid? SessionId { get; set; }
    string? ClientIp { get; set; }
    string? IpLocation { get; set; }
    string? UserAgent { get; set; }
    string? Browser { get; set; }
    string? OperatingSystem { get; set; }
    string? DeviceType { get; set; }
    DateTime CreatedAtUtc { get; set; }
}

/// <summary>
/// Narrow publishing port for platform middleware, authentication, and logging collectors.
/// Business application services must not depend on this port; business activity is captured automatically.
/// </summary>
public interface ILogPublisher
{
    void Publish(ILogEvent logEvent);
    Task PublishImmediateAsync(ILogEvent logEvent, CancellationToken ct = default);
}

/// <summary>Pluggable enricher executed before filtering and redaction.</summary>
public interface ILogEnricher
{
    int Order => 0;
    void Enrich(ILogEvent logEvent);
}

/// <summary>Pluggable filter/sampler deciding whether an event should be captured.</summary>
public interface ILogFilter
{
    int Order => 0;
    bool ShouldCapture(ILogEvent logEvent);
}

/// <summary>Pluggable redactor masking secrets, credentials, PII, and enforcing safe field lengths.</summary>
public interface ILogRedactor
{
    int Order => 0;
    void Redact(ILogEvent logEvent);
}

/// <summary>Pluggable output sink (default: batched PostgreSQL partitioned tables; extensible to OTel/ES/Seq/File).</summary>
public interface ILogSink
{
    Task WriteBatchAsync(IReadOnlyList<ILogEvent> batch, CancellationToken ct = default);
    Task WriteImmediateAsync(ILogEvent logEvent, CancellationToken ct = default);
}

/// <summary>Pluggable offline IP geolocation resolver (never sends user IPs to external public APIs by default).</summary>
public interface IIpLocationResolver
{
    string Resolve(string? ipAddress);
}

public sealed record OperationTitleResult(string TitleKey, string LocalizedTitle, string ModuleKey);

/// <summary>Pluggable resolver translating controller/action/route metadata into localized operation titles.</summary>
public interface IOperationTitleResolver
{
    OperationTitleResult Resolve(string controllerName, string actionName, string httpMethod, string requestPath);
}

/// <summary>Read-only contract allowing Profile to query the current user's own authentication history.</summary>
public interface ILoginHistoryReader
{
    Task<PagedResult<PersonalAuthHistoryItemDto>> ListMineAsync(Guid userId, int page, int pageSize, CancellationToken ct);
}

public sealed record PersonalAuthHistoryItemDto(
    Guid Id,
    string EventType,
    bool IsSuccess,
    string? FailureCode,
    string? ClientIp,
    string? IpLocation,
    string? Browser,
    string? OperatingSystem,
    string? DeviceType,
    Guid? SessionId,
    string TraceId,
    DateTime CreatedAtUtc);

public static class LogExportContract
{
    public const string JobType = "logging.operations.export";
    public const string PermissionCode = "logging.export";
}

public sealed record OperationLogExportFilters(
    string? Action,
    string? ModuleKey,
    string? TraceId,
    Guid? ActorId,
    string? ActorName,
    string? ResourceType,
    string? ResourceId,
    string? Outcome,
    string? ClientIp,
    DateTime? FromUtc,
    DateTime? ToUtc);

public sealed record OperationLogExportRow(
    Guid Id,
    DateTime CreatedAtUtc,
    string? ActorName,
    string LocalizedTitle,
    string Action,
    string ModuleKey,
    string ResourceType,
    string? ResourceId,
    string Outcome,
    int StatusCode,
    long DurationMs,
    string? ClientIp,
    string? IpLocation,
    string? Browser,
    string? OperatingSystem,
    string? DeviceType,
    string TraceId,
    string? RequestSummary);

public interface IOperationLogExportReader
{
    Task<IAsyncEnumerable<OperationLogExportRow>> StreamForExportAsync(
        Guid actorId,
        OperationLogExportFilters filters,
        int maxRows,
        CancellationToken ct);
}

public interface ILogExportEnqueuer
{
    Task<Guid> EnqueueOperationsExportAsync(
        Guid ownerId,
        OperationLogExportFilters filters,
        string correlationId,
        CancellationToken ct);
}
