using EnterpriseAdmin.Api.Common.Models;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Audit.Application;
using EnterpriseAdmin.Api.Modules.Audit.Contracts;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.Api.Modules.Audit.Persistence;

/// <summary>EF Core adapter for bounded Audit event reads.</summary>
public sealed class EfAuditEventReader(AppDbContext db) : IAuditEventReader
{
    public async Task<PagedResult<AuditEventDto>> ListAsync(AuditEventReadQuery query, CancellationToken ct)
    {
        var events = AuditQueryFilter.Apply(
            db.AuditEvents.AsNoTracking(),
            new AuditFilterCriteria(
                query.Action,
                query.TraceId,
                query.ActorId,
                query.ActorName,
                query.ResourceType,
                query.ResourceId,
                query.Outcome,
                query.ClientIp,
                query.FromUtc,
                query.ToUtc),
            isRelational: db.Database.IsRelational());

        var window = await PaginationHelper.WindowAsync(events, query.Page, query.PageSize, query.Cursor, ct);
        var items = await window.Query
            .Select(item => new AuditEventDto(
                item.Id,
                item.ActorId,
                item.ActorName,
                item.Action,
                item.ResourceType,
                item.ResourceId,
                item.Outcome,
                item.TraceId,
                item.MetadataJson,
                item.CreatedAtUtc,
                item.ClientIp))
            .ToListAsync(ct);
        return window.Result(items, item => (item.CreatedAtUtc, item.Id));
    }

    public IAsyncEnumerable<AuditEventDto> ExportAsync(AuditEventReadQuery query, int maxRows, CancellationToken ct)
    {
        var events = AuditQueryFilter.Apply(
            db.AuditEvents.AsNoTracking(),
            new AuditFilterCriteria(
                query.Action,
                query.TraceId,
                query.ActorId,
                query.ActorName,
                query.ResourceType,
                query.ResourceId,
                query.Outcome,
                query.ClientIp,
                query.FromUtc,
                query.ToUtc),
            isRelational: db.Database.IsRelational());

        return events
            .OrderByDescending(item => item.CreatedAtUtc)
            .ThenByDescending(item => item.Id)
            .Take(maxRows)
            .Select(item => new AuditEventDto(
                item.Id,
                item.ActorId,
                item.ActorName,
                item.Action,
                item.ResourceType,
                item.ResourceId,
                item.Outcome,
                item.TraceId,
                item.MetadataJson,
                item.CreatedAtUtc,
                item.ClientIp))
            .AsAsyncEnumerable();
    }

    public Task<AuditEventDto?> GetByIdAsync(Guid eventId, CancellationToken ct) =>
        db.AuditEvents.AsNoTracking()
            .Where(item => item.Id == eventId)
            .Select(item => new AuditEventDto(
                item.Id,
                item.ActorId,
                item.ActorName,
                item.Action,
                item.ResourceType,
                item.ResourceId,
                item.Outcome,
                item.TraceId,
                item.MetadataJson,
                item.CreatedAtUtc,
                item.ClientIp))
            .FirstOrDefaultAsync(ct);
}
