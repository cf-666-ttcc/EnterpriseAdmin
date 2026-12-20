namespace EnterpriseAdmin.Api.Modules.Audit.Entities;

public static class ExceptionLogSources
{
    public const string Http = "Http";
    public const string Hangfire = "Hangfire";
    public const string Cap = "Cap";
    public const string System = "System";
}

public static class DiffLogOperations
{
    public const string Insert = "Insert";
    public const string Update = "Update";
    public const string Delete = "Delete";
}

public static class MessageLogChannels
{
    public const string InApp = "InApp";
    public const string SignalR = "SignalR";
    public const string Announcement = "Announcement";
    public const string Email = "Email";
    public const string Sms = "Sms";
    public const string Webhook = "Webhook";
}

public static class MessageLogStatuses
{
    public const string Sent = "Sent";
    public const string Failed = "Failed";
    public const string Withdrawn = "Withdrawn";
}

public static class EventLogTypes
{
    public const string IntegrationEvent = "IntegrationEvent";
    public const string BackgroundJob = "BackgroundJob";
    public const string RecurringJob = "RecurringJob";
    public const string SystemLifecycle = "SystemLifecycle";
}

public static class EventLogDirections
{
    public const string Published = "Published";
    public const string Consumed = "Consumed";
    public const string Executed = "Executed";
}

public static class EventLogStatuses
{
    public const string Succeeded = "Succeeded";
    public const string Failed = "Failed";
    public const string Retrying = "Retrying";
}

public static class FileLogActions
{
    public const string Upload = "Upload";
    public const string Download = "Download";
    public const string Preview = "Preview";
    public const string JobResultDownload = "JobResultDownload";
    public const string Delete = "Delete";
    public const string Restore = "Restore";
    public const string Purge = "Purge";
}

public static class FileLogOutcomes
{
    public const string Success = "Success";
    public const string Failed = "Failed";
    public const string Denied = "Denied";
}

public sealed class ExceptionLog
{
    public Guid Id { get; set; }
    public string TraceId { get; set; } = string.Empty;
    public string Source { get; set; } = ExceptionLogSources.Http;
    public string Severity { get; set; } = "Error";
    public string? HttpMethod { get; set; }
    public string? RequestPath { get; set; }
    public string? QueryString { get; set; }
    public int? StatusCode { get; set; }
    public string? ErrorCode { get; set; }
    public string ExceptionType { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
    public string? StackTrace { get; set; }
    public Guid? ActorId { get; set; }
    public string? ActorName { get; set; }
    public string? ClientIp { get; set; }
    public string? UserAgent { get; set; }
    public DateTime CreatedAtUtc { get; set; }
}

public sealed class DataDiffLog
{
    public Guid Id { get; set; }
    public string EntityType { get; set; } = string.Empty;
    public string TableName { get; set; } = string.Empty;
    public string EntityId { get; set; } = string.Empty;
    public string Operation { get; set; } = DiffLogOperations.Update;
    public int ChangedFieldCount { get; set; }
    public string ChangesJson { get; set; } = "[]";
    public Guid? ActorId { get; set; }
    public string? ActorName { get; set; }
    public string? ClientIp { get; set; }
    public string TraceId { get; set; } = string.Empty;
    public DateTime CreatedAtUtc { get; set; }
}

public sealed class RequestLog
{
    public Guid Id { get; set; }
    public string TraceId { get; set; } = string.Empty;
    public string HttpMethod { get; set; } = string.Empty;
    public string RequestPath { get; set; } = string.Empty;
    public string? RouteTemplate { get; set; }
    public string? QueryString { get; set; }
    public int StatusCode { get; set; }
    public long DurationMs { get; set; }
    public bool IsSlow { get; set; }
    public long? RequestBytes { get; set; }
    public long? ResponseBytes { get; set; }
    public Guid? ActorId { get; set; }
    public string? ActorName { get; set; }
    public string? ClientIp { get; set; }
    public string? UserAgent { get; set; }
    public string? Browser { get; set; }
    public string? OperatingSystem { get; set; }
    public DateTime CreatedAtUtc { get; set; }
}

public sealed class MessageLog
{
    public Guid Id { get; set; }
    public string Channel { get; set; } = MessageLogChannels.InApp;
    public string Category { get; set; } = "system";
    public string? EventKey { get; set; }
    public string Title { get; set; } = string.Empty;
    public Guid? RecipientId { get; set; }
    public string? RecipientName { get; set; }
    public string? RecipientTarget { get; set; }
    public string Status { get; set; } = MessageLogStatuses.Sent;
    public string? ErrorMessage { get; set; }
    public string? ReferenceType { get; set; }
    public string? ReferenceId { get; set; }
    public string TraceId { get; set; } = string.Empty;
    public DateTime CreatedAtUtc { get; set; }
}

public sealed class AppEventLog
{
    public Guid Id { get; set; }
    public string EventType { get; set; } = EventLogTypes.IntegrationEvent;
    public string EventName { get; set; } = string.Empty;
    public string Direction { get; set; } = EventLogDirections.Published;
    public string? SourceModule { get; set; }
    public string? HandlerName { get; set; }
    public string Status { get; set; } = EventLogStatuses.Succeeded;
    public long? DurationMs { get; set; }
    public int RetryCount { get; set; }
    public string? PayloadJson { get; set; }
    public string? ErrorMessage { get; set; }
    public string? CorrelationId { get; set; }
    public string TraceId { get; set; } = string.Empty;
    public DateTime CreatedAtUtc { get; set; }
}

public sealed class FileLog
{
    public Guid Id { get; set; }
    public Guid? FileId { get; set; }
    public string OriginalFileName { get; set; } = string.Empty;
    public string? StorageKey { get; set; }
    public string? ContentType { get; set; }
    public long SizeBytes { get; set; }
    public string? Purpose { get; set; }
    public string Action { get; set; } = FileLogActions.Upload;
    public string Outcome { get; set; } = FileLogOutcomes.Success;
    public string? FailureCode { get; set; }
    public long? DurationMs { get; set; }
    public Guid? ActorId { get; set; }
    public string? ActorName { get; set; }
    public string? ClientIp { get; set; }
    public string? UserAgent { get; set; }
    public string TraceId { get; set; } = string.Empty;
    public DateTime CreatedAtUtc { get; set; }
}
