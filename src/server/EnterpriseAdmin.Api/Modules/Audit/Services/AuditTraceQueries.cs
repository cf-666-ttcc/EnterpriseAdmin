namespace EnterpriseAdmin.Api.Modules.Audit.Services;

public sealed record AuditEventDetailQuery(Guid EventId, Guid ViewerUserId);

public sealed record AuditReferenceQuery(string? ReferenceType, string? ReferenceId, Guid ViewerUserId);
