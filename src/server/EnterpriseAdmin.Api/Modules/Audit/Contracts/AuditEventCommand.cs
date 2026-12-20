namespace EnterpriseAdmin.Api.Modules.Audit.Contracts;

public sealed record AuditEventCommand(
    Guid? ActorId,
    string ActorName,
    string Action,
    string ResourceType,
    string? ResourceId,
    string Outcome,
    string TraceId,
    IDictionary<string, object?>? Metadata = null);
