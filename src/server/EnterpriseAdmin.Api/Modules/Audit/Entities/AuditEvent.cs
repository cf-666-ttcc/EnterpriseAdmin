namespace EnterpriseAdmin.Api.Modules.Audit.Entities;

public sealed class AuditEvent
{
    public Guid Id { get; set; }
    public Guid? ActorId { get; set; }
    public string ActorName { get; set; } = string.Empty;
    public string Action { get; set; } = string.Empty;
    public string ResourceType { get; set; } = string.Empty;
    public string? ResourceId { get; set; }
    public string Outcome { get; set; } = "Success";
    public string TraceId { get; set; } = string.Empty;
    public string? ClientIp { get; set; }
    public string? MetadataJson { get; set; }
    public DateTime CreatedAtUtc { get; set; }
}
