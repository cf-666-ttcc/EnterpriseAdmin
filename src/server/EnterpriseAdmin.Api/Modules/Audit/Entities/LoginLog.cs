namespace EnterpriseAdmin.Api.Modules.Audit.Entities;

public sealed class LoginLog
{
    public Guid Id { get; set; }
    public Guid? UserId { get; set; }
    public string UserName { get; set; } = string.Empty;
    public string? DisplayName { get; set; }
    public string EventType { get; set; } = string.Empty;
    public string? FailureCode { get; set; }
    public string? ClientIp { get; set; }
    public string? UserAgent { get; set; }
    public string? Browser { get; set; }
    public string? OperatingSystem { get; set; }
    public Guid? SessionId { get; set; }
    public string TraceId { get; set; } = string.Empty;
    public DateTime CreatedAtUtc { get; set; }
}
