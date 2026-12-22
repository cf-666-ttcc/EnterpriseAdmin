namespace EnterpriseAdmin.Api.Modules.Logging.Contracts;

public abstract class LogEventBase(string category) : ILogEvent
{
    public Guid Id { get; init; } = Guid.CreateVersion7();
    public string Category { get; } = category;
    public string TraceId { get; set; } = string.Empty;
    public string? SpanId { get; set; }
    public Guid? ActorId { get; set; }
    public string? ActorName { get; set; }
    public Guid? SessionId { get; set; }
    public string? ClientIp { get; set; }
    public string? IpLocation { get; set; }
    public string? UserAgent { get; set; }
    public string? Browser { get; set; }
    public string? OperatingSystem { get; set; }
    public string? DeviceType { get; set; }
    public DateTime CreatedAtUtc { get; set; }
}

public sealed class AccessLogEvent() : LogEventBase("access")
{
    public string HttpMethod { get; set; } = string.Empty;
    public string RequestPath { get; set; } = string.Empty;
    public string? RouteTemplate { get; set; }
    public string? QueryString { get; set; }
    public int StatusCode { get; set; }
    public long DurationMs { get; set; }
    public bool IsSlow { get; set; }
    public long? RequestBytes { get; set; }
    public long? ResponseBytes { get; set; }
    public string? Referer { get; set; }
}

public sealed class OperationLogEvent() : LogEventBase("operations")
{
    public string Action { get; set; } = string.Empty;
    public string TitleKey { get; set; } = string.Empty;
    public string LocalizedTitle { get; set; } = string.Empty;
    public string ModuleKey { get; set; } = string.Empty;
    public string ResourceType { get; set; } = string.Empty;
    public string? ResourceId { get; set; }
    public string HttpMethod { get; set; } = string.Empty;
    public string RequestPath { get; set; } = string.Empty;
    public int StatusCode { get; set; }
    public long DurationMs { get; set; }
    public string Outcome { get; set; } = "Success";
    public string? FailureCode { get; set; }
    public string? RequestSummary { get; set; }
}

public sealed class AuthLogEvent() : LogEventBase("auth")
{
    public string UserName { get; set; } = string.Empty;
    public string? DisplayName { get; set; }
    public string EventType { get; set; } = string.Empty;
    public bool IsSuccess { get; set; }
    public string? FailureCode { get; set; }
    public string? Reason { get; set; }
}

public sealed class ExceptionLogEvent() : LogEventBase("exceptions")
{
    public string Source { get; set; } = "Http";
    public string Severity { get; set; } = "Error";
    public string? HttpMethod { get; set; }
    public string? RequestPath { get; set; }
    public string? QueryString { get; set; }
    public int? StatusCode { get; set; }
    public string? ErrorCode { get; set; }
    public string ExceptionType { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
    public string? StackTrace { get; set; }
}

public sealed class FieldChangeItem
{
    public string FieldName { get; set; } = string.Empty;
    public string? FieldDisplayName { get; set; }
    public string? BeforeValue { get; set; }
    public string? AfterValue { get; set; }
}

public sealed class DataChangeLogEvent() : LogEventBase("data_changes")
{
    public string EntityType { get; set; } = string.Empty;
    public string TableName { get; set; } = string.Empty;
    public string EntityId { get; set; } = string.Empty;
    public string Operation { get; set; } = "Update";
    public List<FieldChangeItem> Fields { get; set; } = [];
    public string? SummaryJson { get; set; }
}

public sealed class PermissionChangeLogEvent() : LogEventBase("permission_changes")
{
    public string ChangeCategory { get; set; } = string.Empty;
    public string Operation { get; set; } = "Update";
    public string TargetType { get; set; } = string.Empty;
    public string TargetId { get; set; } = string.Empty;
    public string? TargetName { get; set; }
    public string? PermissionCode { get; set; }
    public string? ScopeBefore { get; set; }
    public string? ScopeAfter { get; set; }
    public string? BeforeJson { get; set; }
    public string? AfterJson { get; set; }
}

public sealed class PolicyHitLogEvent() : LogEventBase("policy_hits")
{
    public string PolicyType { get; set; } = string.Empty;
    public string PolicyName { get; set; } = string.Empty;
    public string? RequiredPermissions { get; set; }
    public string? MatchedPermission { get; set; }
    public string? DataScopeType { get; set; }
    public int? AllowedDepartmentCount { get; set; }
    public bool? IncludeSelf { get; set; }
    public string Decision { get; set; } = "Allow";
    public string? DenyReasonCode { get; set; }
    public string? HttpMethod { get; set; }
    public string? RequestPath { get; set; }
    public string? ResourceType { get; set; }
    public string? ResourceId { get; set; }
}

public sealed class OutboundHttpLogEvent() : LogEventBase("outbound_http")
{
    public string ClientName { get; set; } = "default";
    public string HttpMethod { get; set; } = string.Empty;
    public string TargetUrl { get; set; } = string.Empty;
    public string TargetHost { get; set; } = string.Empty;
    public int? StatusCode { get; set; }
    public bool IsSuccess { get; set; }
    public long DurationMs { get; set; }
    public string? RequestHeadersSummary { get; set; }
    public string? RequestBodySummary { get; set; }
    public string? ResponseBodySummary { get; set; }
    public string? ErrorType { get; set; }
    public string? ErrorMessage { get; set; }
}

public sealed class SystemEventLogEvent() : LogEventBase("system_events")
{
    public string EventCategory { get; set; } = SystemEventCategories.BackgroundJob;
    public string EventName { get; set; } = string.Empty;
    public string Direction { get; set; } = SystemEventDirections.Executed;
    public string Status { get; set; } = SystemEventStatuses.Succeeded;
    public long? DurationMs { get; set; }
    public string? Target { get; set; }
    public string? Summary { get; set; }
    public string? ErrorCode { get; set; }
    public string? ErrorMessage { get; set; }
}
