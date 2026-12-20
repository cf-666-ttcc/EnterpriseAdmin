using System.Text.Json;
using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Audit.Contracts;
using EnterpriseAdmin.Api.Modules.Audit.Entities;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.Api.Modules.Audit.Services;

public sealed class AuditTraceService(
    AppDbContext db,
    IEnumerable<IAuditTraceProvider> providers)
{
    private const int MaxRelatedEvents = 50;
    private const int MaxReferenceIdLength = 128;

    private readonly IReadOnlyList<IAuditTraceProvider> _orderedProviders = providers
        .OrderBy(p => p.Order)
        .ToArray();

    public async Task<AuditEventDetailDto> GetDetailAsync(AuditEventDetailQuery query, CancellationToken ct)
    {
        var id = query.EventId;
        var viewerUserId = query.ViewerUserId;
        var ev = await db.AuditEvents
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == id, ct)
            ?? throw ApiException.NotFound("AUDIT_EVENT_NOT_FOUND", "审计记录不存在");

        return await BuildDetailAsync(ev, viewerUserId, ct);
    }

    public async Task<AuditEventDetailDto> LookupByReferenceAsync(AuditReferenceQuery query, CancellationToken ct)
    {
        var refType = query.ReferenceType;
        var refId = query.ReferenceId;
        var viewerUserId = query.ViewerUserId;
        var normalizedType = refType?.Trim() ?? string.Empty;
        var normalizedId = refId?.Trim() ?? string.Empty;

        if (!AuditReferenceTypes.All.Contains(normalizedType)
            || string.IsNullOrEmpty(normalizedId)
            || normalizedId.Length > MaxReferenceIdLength)
        {
            throw ApiException.BadRequest("AUDIT_REFERENCE_INVALID", "不支持的审计关联类型或关联标识无效");
        }

        AuditEvent? anchor = null;

        if (string.Equals(normalizedType, AuditReferenceTypes.AuditEvent, StringComparison.Ordinal))
        {
            if (!Guid.TryParse(normalizedId, out var eventId))
            {
                throw ApiException.BadRequest("AUDIT_REFERENCE_INVALID", "审计事件标识格式无效");
            }

            anchor = await db.AuditEvents
                .AsNoTracking()
                .FirstOrDefaultAsync(a => a.Id == eventId, ct);
        }
        else if (string.Equals(normalizedType, AuditReferenceTypes.TraceId, StringComparison.Ordinal))
        {
            anchor = await db.AuditEvents
                .AsNoTracking()
                .Where(a => a.TraceId == normalizedId)
                .OrderByDescending(a => a.CreatedAtUtc)
                .ThenByDescending(a => a.Id)
                .FirstOrDefaultAsync(ct);
        }
        else
        {
            if (!Guid.TryParse(normalizedId, out _))
            {
                throw ApiException.BadRequest("AUDIT_REFERENCE_INVALID", "关联业务标识必须为有效的 GUID");
            }

            foreach (var provider in _orderedProviders)
            {
                anchor = await provider.TryFindAnchorEventAsync(new AuditResourceKey(normalizedType, normalizedId), ct);
                if (anchor is not null)
                {
                    break;
                }
            }
        }

        if (anchor is null)
        {
            throw ApiException.NotFound("AUDIT_REFERENCE_NOT_FOUND", "未找到与该关联标识对应的审计记录");
        }

        return await BuildDetailAsync(anchor, viewerUserId, ct);
    }

    private async Task<AuditEventDetailDto> BuildDetailAsync(AuditEvent ev, Guid viewerUserId, CancellationToken ct)
    {
        var metadata = ParseMetadata(ev.MetadataJson);
        var context = new AuditTraceContext(ev, viewerUserId, metadata);

        AuditTraceContribution? contribution = null;
        foreach (var provider in _orderedProviders)
        {
            contribution = await provider.TryResolveAsync(context, ct);
            if (contribution is not null)
            {
                break;
            }
        }

        var relatedEvents = await LoadRelatedEventsAsync(ev, contribution?.RelatedResourceKeys, ct);

        var correlation = contribution is not null
            ? new AuditCorrelationSummaryDto(
                contribution.ChainType,
                contribution.CorrelationStatus,
                contribution.PrimaryResourceType,
                contribution.PrimaryResourceId,
                contribution.JobId,
                contribution.ScheduleRunId)
            : new AuditCorrelationSummaryDto(
                ChainType: "None",
                CorrelationStatus: "Unrecorded",
                PrimaryResourceType: ev.ResourceType,
                PrimaryResourceId: ev.ResourceId,
                JobId: null,
                ScheduleRunId: null);

        return new AuditEventDetailDto(
            Event: MapEvent(ev),
            Correlation: correlation,
            RelatedEvents: relatedEvents,
            PositionImport: contribution?.PositionImport,
            Announcement: contribution?.Announcement,
            BackgroundJob: contribution?.BackgroundJob);
    }

    private async Task<IReadOnlyList<AuditEventDto>> LoadRelatedEventsAsync(
        AuditEvent anchor,
        IReadOnlyList<AuditResourceKey>? keys,
        CancellationToken ct)
    {
        var collected = new Dictionary<Guid, AuditEvent>
        {
            [anchor.Id] = anchor
        };

        if (!string.IsNullOrWhiteSpace(anchor.TraceId))
        {
            var sameTrace = await db.AuditEvents
                .AsNoTracking()
                .Where(a => a.TraceId == anchor.TraceId)
                .OrderBy(a => a.CreatedAtUtc)
                .ThenBy(a => a.Id)
                .Take(MaxRelatedEvents)
                .ToListAsync(ct);

            foreach (var item in sameTrace)
            {
                collected.TryAdd(item.Id, item);
            }
        }

        if (keys is { Count: > 0 })
        {
            foreach (var key in keys.Distinct())
            {
                if (string.IsNullOrWhiteSpace(key.ResourceType) || string.IsNullOrWhiteSpace(key.ResourceId))
                {
                    continue;
                }

                var byResource = await db.AuditEvents
                    .AsNoTracking()
                    .Where(a => a.ResourceType == key.ResourceType && a.ResourceId == key.ResourceId)
                    .OrderBy(a => a.CreatedAtUtc)
                    .ThenBy(a => a.Id)
                    .Take(MaxRelatedEvents)
                    .ToListAsync(ct);

                foreach (var item in byResource)
                {
                    collected.TryAdd(item.Id, item);
                }
            }
        }

        return collected.Values
            .OrderBy(a => a.CreatedAtUtc)
            .ThenBy(a => a.Id)
            .Take(MaxRelatedEvents)
            .Select(MapEvent)
            .ToList();
    }

    private static AuditEventDto MapEvent(AuditEvent a) => new(
        a.Id,
        a.ActorId,
        a.ActorName,
        a.Action,
        a.ResourceType,
        a.ResourceId,
        a.Outcome,
        a.TraceId,
        a.MetadataJson,
        a.CreatedAtUtc,
        a.ClientIp);

    private static Dictionary<string, string> ParseMetadata(string? metadataJson)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(metadataJson))
        {
            return result;
        }

        try
        {
            using var doc = JsonDocument.Parse(metadataJson);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                return result;
            }

            foreach (var prop in doc.RootElement.EnumerateObject())
            {
                var value = prop.Value.ValueKind switch
                {
                    JsonValueKind.String => prop.Value.GetString(),
                    JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False => prop.Value.GetRawText(),
                    _ => null
                };
                if (!string.IsNullOrWhiteSpace(value))
                {
                    result[prop.Name] = value;
                }
            }
        }
        catch (JsonException)
        {
            // Ignore malformed legacy metadata without guessing links
        }

        return result;
    }
}
