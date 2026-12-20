using System.Globalization;
using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Audit.Dtos;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.Api.Modules.Audit.Services;

/// <summary>
/// Correlates all 8 structured log streams (Login, Audit/Operation, Exception, Diff, Request, Message, Event, File)
/// by TraceId into a unified chronological timeline for rapid root-cause investigation.
/// </summary>
public sealed class TraceTimelineService(AppDbContext db)
{
    private const int MaxPerCategory = 50;

    public async Task<TraceTimelineDto> GetByTraceIdAsync(string traceId, CancellationToken ct)
    {
        var normalized = traceId?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(normalized) || normalized.Length > 128)
        {
            throw ApiException.BadRequest("TRACE_ID_INVALID", "TraceId 格式无效或超出长度限制");
        }

        var entries = new List<TraceTimelineEntryDto>();
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);

        var logins = await db.LoginLogs.AsNoTracking()
            .Where(x => x.TraceId == normalized)
            .OrderBy(x => x.CreatedAtUtc).ThenBy(x => x.Id)
            .Take(MaxPerCategory)
            .Select(x => new TraceTimelineEntryDto(
                "login",
                x.Id,
                $"{x.EventType} ({x.UserName})",
                x.EventType == LoginEventTypes.LoginFailure || x.EventType == LoginEventTypes.AccountLocked ? "Failed" : "Success",
                x.DisplayName ?? x.UserName,
                x.FailureCode ?? x.ClientIp,
                null,
                x.CreatedAtUtc))
            .ToListAsync(ct);
        AddCategory("login", logins);

        var audits = await db.AuditEvents.AsNoTracking()
            .Where(x => x.TraceId == normalized)
            .OrderBy(x => x.CreatedAtUtc).ThenBy(x => x.Id)
            .Take(MaxPerCategory)
            .Select(x => new TraceTimelineEntryDto(
                "operation",
                x.Id,
                x.Action,
                x.Outcome,
                x.ActorName,
                x.ResourceId != null ? $"{x.ResourceType} #{x.ResourceId}" : x.ResourceType,
                null,
                x.CreatedAtUtc))
            .ToListAsync(ct);
        AddCategory("operation", audits);

        var exceptions = await db.ExceptionLogs.AsNoTracking()
            .Where(x => x.TraceId == normalized)
            .OrderBy(x => x.CreatedAtUtc).ThenBy(x => x.Id)
            .Take(MaxPerCategory)
            .Select(x => new TraceTimelineEntryDto(
                "exception",
                x.Id,
                $"{x.ExceptionType} ({x.Source})",
                x.Severity,
                x.ActorName,
                x.Message,
                null,
                x.CreatedAtUtc))
            .ToListAsync(ct);
        AddCategory("exception", exceptions);

        var diffs = await db.DataDiffLogs.AsNoTracking()
            .Where(x => x.TraceId == normalized)
            .OrderBy(x => x.CreatedAtUtc).ThenBy(x => x.Id)
            .Take(MaxPerCategory)
            .Select(x => new TraceTimelineEntryDto(
                "diff",
                x.Id,
                $"{x.Operation} {x.EntityType}",
                x.Operation,
                x.ActorName,
                $"{x.TableName} #{x.EntityId} ({x.ChangedFieldCount} fields)",
                null,
                x.CreatedAtUtc))
            .ToListAsync(ct);
        AddCategory("diff", diffs);

        var requestRows = await db.RequestLogs.AsNoTracking()
            .Where(x => x.TraceId == normalized)
            .OrderBy(x => x.CreatedAtUtc).ThenBy(x => x.Id)
            .Take(MaxPerCategory)
            .Select(x => new { x.Id, x.HttpMethod, x.RequestPath, x.StatusCode, x.ActorName, x.RouteTemplate, x.DurationMs, x.CreatedAtUtc })
            .ToListAsync(ct);
        var requests = requestRows.Select(x => new TraceTimelineEntryDto(
            "request",
            x.Id,
            $"{x.HttpMethod} {x.RequestPath}",
            x.StatusCode.ToString(CultureInfo.InvariantCulture),
            x.ActorName,
            x.RouteTemplate ?? x.RequestPath,
            x.DurationMs,
            x.CreatedAtUtc)).ToList();
        AddCategory("request", requests);

        var messages = await db.MessageLogs.AsNoTracking()
            .Where(x => x.TraceId == normalized)
            .OrderBy(x => x.CreatedAtUtc).ThenBy(x => x.Id)
            .Take(MaxPerCategory)
            .Select(x => new TraceTimelineEntryDto(
                "message",
                x.Id,
                $"[{x.Channel}] {x.Title}",
                x.Status,
                x.RecipientName ?? x.RecipientTarget,
                x.ErrorMessage ?? x.EventKey,
                null,
                x.CreatedAtUtc))
            .ToListAsync(ct);
        AddCategory("message", messages);

        var events = await db.EventLogs.AsNoTracking()
            .Where(x => x.TraceId == normalized || x.CorrelationId == normalized)
            .OrderBy(x => x.CreatedAtUtc).ThenBy(x => x.Id)
            .Take(MaxPerCategory)
            .Select(x => new TraceTimelineEntryDto(
                "event",
                x.Id,
                $"{x.Direction} {x.EventName}",
                x.Status,
                x.HandlerName ?? x.SourceModule,
                x.ErrorMessage ?? x.EventType,
                x.DurationMs,
                x.CreatedAtUtc))
            .ToListAsync(ct);
        AddCategory("event", events);

        var files = await db.FileLogs.AsNoTracking()
            .Where(x => x.TraceId == normalized)
            .OrderBy(x => x.CreatedAtUtc).ThenBy(x => x.Id)
            .Take(MaxPerCategory)
            .Select(x => new TraceTimelineEntryDto(
                "file",
                x.Id,
                $"{x.Action}: {x.OriginalFileName}",
                x.Outcome,
                x.ActorName,
                x.FailureCode ?? x.Purpose,
                x.DurationMs,
                x.CreatedAtUtc))
            .ToListAsync(ct);
        AddCategory("file", files);

        entries.Sort((a, b) =>
        {
            var cmp = a.CreatedAtUtc.CompareTo(b.CreatedAtUtc);
            return cmp != 0 ? cmp : a.Id.CompareTo(b.Id);
        });

        return new TraceTimelineDto(normalized, entries.Count, counts, entries);

        void AddCategory(string key, List<TraceTimelineEntryDto> list)
        {
            counts[key] = list.Count;
            entries.AddRange(list);
        }
    }
}
