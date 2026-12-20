namespace EnterpriseAdmin.Api.Modules.Audit.Contracts;

public sealed record AuditEventListFilters(
    int? Page = null,
    int? PageSize = null,
    string? Action = null,
    string? TraceId = null,
    DateTime? FromUtc = null,
    DateTime? ToUtc = null,
    string? Cursor = null,
    Guid? ActorId = null,
    string? ActorName = null,
    string? ResourceType = null,
    string? ResourceId = null,
    string? Outcome = null,
    string? ClientIp = null);

public sealed record AuditEventExportFilters(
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

public sealed record AuditEventExportQuery(
    Guid ViewerUserId,
    AuditEventExportFilters Filters,
    int MaxRows);

public sealed record AuditReferenceLookupFilters(string RefType, string RefId);

public sealed record AuditEventListQuery(AuditEventListFilters Filters, Guid ViewerUserId);

public sealed record AuditEventByIdQuery(Guid EventId, Guid ViewerUserId);

public sealed record AuditEventDto(
    Guid Id,
    Guid? ActorId,
    string ActorName,
    string Action,
    string ResourceType,
    string? ResourceId,
    string Outcome,
    string TraceId,
    string? MetadataJson,
    DateTime CreatedAtUtc,
    string? ClientIp = null);
