using EnterpriseAdmin.Api.Common.Models;
using EnterpriseAdmin.Api.Modules.Audit.Contracts;

namespace EnterpriseAdmin.Api.Modules.Audit.Application;

public sealed record AuditEventReadQuery(
    int Page,
    int PageSize,
    string? Action,
    string? TraceId,
    DateTime? FromUtc,
    DateTime? ToUtc,
    string? Cursor,
    Guid? ActorId,
    string? ActorName,
    string? ResourceType,
    string? ResourceId,
    string? Outcome,
    string? ClientIp);

/// <summary>
/// Persistence port for Audit event projections. It accepts a bounded query and returns DTOs,
/// never an EF queryable or tracked entity.
/// </summary>
public interface IAuditEventReader
{
    Task<PagedResult<AuditEventDto>> ListAsync(AuditEventReadQuery query, CancellationToken ct);

    IAsyncEnumerable<AuditEventDto> ExportAsync(AuditEventReadQuery query, int maxRows, CancellationToken ct);

    Task<AuditEventDto?> GetByIdAsync(Guid eventId, CancellationToken ct);
}
