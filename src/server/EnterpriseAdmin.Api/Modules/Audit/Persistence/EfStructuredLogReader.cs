using System.Globalization;
using EnterpriseAdmin.Api.Common.Models;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Audit.Application;
using EnterpriseAdmin.Api.Modules.Audit.Contracts;
using EnterpriseAdmin.Api.Modules.Audit.Dtos;
using EnterpriseAdmin.Api.Modules.Audit.Entities;
using EnterpriseAdmin.Api.Modules.Audit.Services;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.Api.Modules.Audit.Persistence;

public sealed class EfStructuredLogReader(AppDbContext db) : IStructuredLogReader
{
    public async Task<PagedResult<ExceptionLogDto>> ListExceptionsAsync(ExceptionLogReadQuery q, CancellationToken ct)
    {
        var isRelational = db.Database.IsRelational();
        var query = db.ExceptionLogs.AsNoTracking().AsQueryable();

        if (!string.IsNullOrWhiteSpace(q.Source))
        {
            var s = q.Source.Trim();
            query = query.Where(x => x.Source == s);
        }

        if (!string.IsNullOrWhiteSpace(q.Severity))
        {
            var severity = q.Severity.Trim();
            query = query.Where(x => x.Severity == severity);
        }

        if (!string.IsNullOrWhiteSpace(q.ExceptionType))
        {
            var raw = q.ExceptionType.Trim();
            query = isRelational
                ? query.Where(x => EF.Functions.ILike(x.ExceptionType, SearchPattern.ContainsLiteral(raw), "!"))
                : query.Where(x => x.ExceptionType.Contains(raw, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(q.Path))
        {
            var raw = q.Path.Trim();
            query = isRelational
                ? query.Where(x => x.RequestPath != null && EF.Functions.ILike(x.RequestPath, SearchPattern.ContainsLiteral(raw), "!"))
                : query.Where(x => x.RequestPath != null && x.RequestPath.Contains(raw, StringComparison.OrdinalIgnoreCase));
        }

        if (q.StatusCode.HasValue)
        {
            query = query.Where(x => x.StatusCode == q.StatusCode.Value);
        }

        if (!string.IsNullOrWhiteSpace(q.TraceId))
        {
            var tid = q.TraceId.Trim();
            query = query.Where(x => x.TraceId == tid);
        }

        if (q.FromUtc.HasValue) query = query.Where(x => x.CreatedAtUtc >= q.FromUtc.Value);
        if (q.ToUtc.HasValue) query = query.Where(x => x.CreatedAtUtc <= q.ToUtc.Value);

        var total = await query.CountAsync(ct);
        var items = await query
            .OrderByDescending(x => x.CreatedAtUtc)
            .ThenByDescending(x => x.Id)
            .Skip((q.Page - 1) * q.PageSize)
            .Take(q.PageSize)
            .Select(x => new ExceptionLogDto(
                x.Id, x.TraceId, x.Source, x.Severity, x.HttpMethod, x.RequestPath, x.QueryString,
                x.StatusCode, x.ErrorCode, x.ExceptionType, x.Message, x.StackTrace,
                x.ActorId, x.ActorName, x.ClientIp, x.UserAgent, x.CreatedAtUtc))
            .ToListAsync(ct);

        return new PagedResult<ExceptionLogDto>(items, q.Page, q.PageSize, total);
    }

    public async Task<ExceptionLogSummaryDto> GetExceptionSummaryAsync(DateTime sinceUtc, CancellationToken ct)
    {
        var recent = await db.ExceptionLogs.AsNoTracking()
            .Where(x => x.CreatedAtUtc >= sinceUtc)
            .Select(x => new { x.Source, x.StatusCode, x.ExceptionType, x.RequestPath })
            .ToListAsync(ct);

        var topTypes = recent
            .GroupBy(x => x.ExceptionType, StringComparer.OrdinalIgnoreCase)
            .Select(g => new LogTopCountDto(g.Key, g.Count()))
            .OrderByDescending(x => x.Count).ThenBy(x => x.Key, StringComparer.Ordinal)
            .Take(5).ToList();

        var topPaths = recent
            .Where(x => !string.IsNullOrWhiteSpace(x.RequestPath))
            .GroupBy(x => x.RequestPath!, StringComparer.OrdinalIgnoreCase)
            .Select(g => new LogTopCountDto(g.Key, g.Count()))
            .OrderByDescending(x => x.Count).ThenBy(x => x.Key, StringComparer.Ordinal)
            .Take(5).ToList();

        return new ExceptionLogSummaryDto(
            Total24h: recent.Count,
            ServerError5xxCount: recent.Count(x => x.StatusCode >= 500),
            BackgroundFailureCount: recent.Count(x => x.Source is ExceptionLogSources.Hangfire or ExceptionLogSources.Cap),
            UniqueExceptionTypeCount: recent.Select(x => x.ExceptionType).Distinct(StringComparer.OrdinalIgnoreCase).Count(),
            TopExceptionTypes: topTypes,
            TopPaths: topPaths);
    }

    public async Task<ExceptionLogDto?> FindExceptionByIdAsync(Guid id, CancellationToken ct) =>
        await db.ExceptionLogs.AsNoTracking()
            .Where(x => x.Id == id)
            .Select(x => new ExceptionLogDto(
                x.Id, x.TraceId, x.Source, x.Severity, x.HttpMethod, x.RequestPath, x.QueryString,
                x.StatusCode, x.ErrorCode, x.ExceptionType, x.Message, x.StackTrace,
                x.ActorId, x.ActorName, x.ClientIp, x.UserAgent, x.CreatedAtUtc))
            .FirstOrDefaultAsync(ct);

    public async Task<PagedResult<DataDiffLogDto>> ListDiffsAsync(DataDiffLogReadQuery q, CancellationToken ct)
    {
        var isRelational = db.Database.IsRelational();
        var query = db.DataDiffLogs.AsNoTracking().AsQueryable();

        if (!string.IsNullOrWhiteSpace(q.EntityType))
        {
            var raw = q.EntityType.Trim();
            query = isRelational
                ? query.Where(x => EF.Functions.ILike(x.EntityType, SearchPattern.ContainsLiteral(raw), "!")
                    || EF.Functions.ILike(x.TableName, SearchPattern.ContainsLiteral(raw), "!"))
                : query.Where(x => x.EntityType.Contains(raw, StringComparison.OrdinalIgnoreCase)
                    || x.TableName.Contains(raw, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(q.EntityId))
        {
            var eid = q.EntityId.Trim();
            query = query.Where(x => x.EntityId == eid);
        }

        if (!string.IsNullOrWhiteSpace(q.Operation))
        {
            var op = q.Operation.Trim();
            query = query.Where(x => x.Operation == op);
        }

        if (!string.IsNullOrWhiteSpace(q.ActorName))
        {
            var raw = q.ActorName.Trim();
            query = isRelational
                ? query.Where(x => x.ActorName != null && EF.Functions.ILike(x.ActorName, SearchPattern.ContainsLiteral(raw), "!"))
                : query.Where(x => x.ActorName != null && x.ActorName.Contains(raw, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(q.TraceId))
        {
            var tid = q.TraceId.Trim();
            query = query.Where(x => x.TraceId == tid);
        }

        if (q.FromUtc.HasValue) query = query.Where(x => x.CreatedAtUtc >= q.FromUtc.Value);
        if (q.ToUtc.HasValue) query = query.Where(x => x.CreatedAtUtc <= q.ToUtc.Value);

        var total = await query.CountAsync(ct);
        var items = await query
            .OrderByDescending(x => x.CreatedAtUtc)
            .ThenByDescending(x => x.Id)
            .Skip((q.Page - 1) * q.PageSize)
            .Take(q.PageSize)
            .Select(x => new DataDiffLogDto(
                x.Id, x.EntityType, x.TableName, x.EntityId, x.Operation,
                x.ChangedFieldCount, x.ChangesJson, x.ActorId, x.ActorName,
                x.ClientIp, x.TraceId, x.CreatedAtUtc))
            .ToListAsync(ct);

        return new PagedResult<DataDiffLogDto>(items, q.Page, q.PageSize, total);
    }

    public async Task<DataDiffLogDto?> FindDiffByIdAsync(Guid id, CancellationToken ct) =>
        await db.DataDiffLogs.AsNoTracking()
            .Where(x => x.Id == id)
            .Select(x => new DataDiffLogDto(
                x.Id, x.EntityType, x.TableName, x.EntityId, x.Operation,
                x.ChangedFieldCount, x.ChangesJson, x.ActorId, x.ActorName,
                x.ClientIp, x.TraceId, x.CreatedAtUtc))
            .FirstOrDefaultAsync(ct);

    public async Task<PagedResult<RequestLogDto>> ListRequestsAsync(RequestLogReadQuery q, CancellationToken ct)
    {
        var isRelational = db.Database.IsRelational();
        var query = db.RequestLogs.AsNoTracking().AsQueryable();

        if (!string.IsNullOrWhiteSpace(q.Method))
        {
            var m = q.Method.Trim().ToUpperInvariant();
            query = query.Where(x => x.HttpMethod == m);
        }

        if (!string.IsNullOrWhiteSpace(q.Path))
        {
            var raw = q.Path.Trim();
            query = isRelational
                ? query.Where(x => EF.Functions.ILike(x.RequestPath, SearchPattern.ContainsLiteral(raw), "!")
                    || (x.RouteTemplate != null && EF.Functions.ILike(x.RouteTemplate, SearchPattern.ContainsLiteral(raw), "!")))
                : query.Where(x => x.RequestPath.Contains(raw, StringComparison.OrdinalIgnoreCase)
                    || (x.RouteTemplate != null && x.RouteTemplate.Contains(raw, StringComparison.OrdinalIgnoreCase)));
        }

        if (!string.IsNullOrWhiteSpace(q.StatusClass))
        {
            query = q.StatusClass.Trim().ToLowerInvariant() switch
            {
                "2xx" => query.Where(x => x.StatusCode >= 200 && x.StatusCode < 300),
                "3xx" => query.Where(x => x.StatusCode >= 300 && x.StatusCode < 400),
                "4xx" => query.Where(x => x.StatusCode >= 400 && x.StatusCode < 500),
                "5xx" => query.Where(x => x.StatusCode >= 500),
                _ => int.TryParse(q.StatusClass.Trim(), out var exact) ? query.Where(x => x.StatusCode == exact) : query
            };
        }

        if (q.SlowOnly.HasValue)
        {
            query = query.Where(x => x.IsSlow == q.SlowOnly.Value);
        }

        if (!string.IsNullOrWhiteSpace(q.ActorName))
        {
            var raw = q.ActorName.Trim();
            query = isRelational
                ? query.Where(x => x.ActorName != null && EF.Functions.ILike(x.ActorName, SearchPattern.ContainsLiteral(raw), "!"))
                : query.Where(x => x.ActorName != null && x.ActorName.Contains(raw, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(q.ClientIp))
        {
            var ip = q.ClientIp.Trim();
            query = query.Where(x => x.ClientIp != null && x.ClientIp.StartsWith(ip));
        }

        if (!string.IsNullOrWhiteSpace(q.TraceId))
        {
            var tid = q.TraceId.Trim();
            query = query.Where(x => x.TraceId == tid);
        }

        if (q.FromUtc.HasValue) query = query.Where(x => x.CreatedAtUtc >= q.FromUtc.Value);
        if (q.ToUtc.HasValue) query = query.Where(x => x.CreatedAtUtc <= q.ToUtc.Value);

        var total = await query.CountAsync(ct);
        var items = await query
            .OrderByDescending(x => x.CreatedAtUtc)
            .ThenByDescending(x => x.Id)
            .Skip((q.Page - 1) * q.PageSize)
            .Take(q.PageSize)
            .Select(x => new RequestLogDto(
                x.Id, x.TraceId, x.HttpMethod, x.RequestPath, x.RouteTemplate, x.QueryString,
                x.StatusCode, x.DurationMs, x.IsSlow, x.RequestBytes, x.ResponseBytes,
                x.ActorId, x.ActorName, x.ClientIp, x.Browser, x.OperatingSystem, x.CreatedAtUtc))
            .ToListAsync(ct);

        return new PagedResult<RequestLogDto>(items, q.Page, q.PageSize, total);
    }

    public async Task<RequestLogSummaryDto> GetRequestSummaryAsync(DateTime sinceUtc, CancellationToken ct)
    {
        var recent = await db.RequestLogs.AsNoTracking()
            .Where(x => x.CreatedAtUtc >= sinceUtc)
            .Select(x => new { x.StatusCode, x.DurationMs, x.IsSlow, x.RouteTemplate, x.RequestPath })
            .ToListAsync(ct);

        var avgMs = recent.Count > 0 ? (long)Math.Round(recent.Average(x => x.DurationMs)) : 0L;
        var topSlowRoutes = recent
            .Where(x => x.IsSlow)
            .GroupBy(x => x.RouteTemplate ?? x.RequestPath, StringComparer.OrdinalIgnoreCase)
            .Select(g => new LogTopCountDto(g.Key, g.Count()))
            .OrderByDescending(x => x.Count).ThenBy(x => x.Key, StringComparer.Ordinal)
            .Take(5).ToList();

        return new RequestLogSummaryDto(
            Total24h: recent.Count,
            SlowCount: recent.Count(x => x.IsSlow),
            ClientError4xxCount: recent.Count(x => x.StatusCode >= 400 && x.StatusCode < 500),
            ServerError5xxCount: recent.Count(x => x.StatusCode >= 500),
            AvgDurationMs: avgMs,
            TopSlowRoutes: topSlowRoutes);
    }

    public async Task<PagedResult<MessageLogDto>> ListMessagesAsync(MessageLogReadQuery q, CancellationToken ct)
    {
        var isRelational = db.Database.IsRelational();
        var query = db.MessageLogs.AsNoTracking().AsQueryable();

        if (!string.IsNullOrWhiteSpace(q.Channel))
        {
            var c = q.Channel.Trim();
            query = query.Where(x => x.Channel == c);
        }

        if (!string.IsNullOrWhiteSpace(q.Status))
        {
            var s = q.Status.Trim();
            query = query.Where(x => x.Status == s);
        }

        if (!string.IsNullOrWhiteSpace(q.Category))
        {
            var cat = q.Category.Trim();
            query = query.Where(x => x.Category == cat);
        }

        if (!string.IsNullOrWhiteSpace(q.Keyword))
        {
            var raw = q.Keyword.Trim();
            query = isRelational
                ? query.Where(x => EF.Functions.ILike(x.Title, SearchPattern.ContainsLiteral(raw), "!")
                    || (x.RecipientName != null && EF.Functions.ILike(x.RecipientName, SearchPattern.ContainsLiteral(raw), "!"))
                    || (x.RecipientTarget != null && EF.Functions.ILike(x.RecipientTarget, SearchPattern.ContainsLiteral(raw), "!")))
                : query.Where(x => x.Title.Contains(raw, StringComparison.OrdinalIgnoreCase)
                    || (x.RecipientName != null && x.RecipientName.Contains(raw, StringComparison.OrdinalIgnoreCase))
                    || (x.RecipientTarget != null && x.RecipientTarget.Contains(raw, StringComparison.OrdinalIgnoreCase)));
        }

        if (!string.IsNullOrWhiteSpace(q.TraceId))
        {
            var tid = q.TraceId.Trim();
            query = query.Where(x => x.TraceId == tid);
        }

        if (q.FromUtc.HasValue) query = query.Where(x => x.CreatedAtUtc >= q.FromUtc.Value);
        if (q.ToUtc.HasValue) query = query.Where(x => x.CreatedAtUtc <= q.ToUtc.Value);

        var total = await query.CountAsync(ct);
        var items = await query
            .OrderByDescending(x => x.CreatedAtUtc)
            .ThenByDescending(x => x.Id)
            .Skip((q.Page - 1) * q.PageSize)
            .Take(q.PageSize)
            .Select(x => new MessageLogDto(
                x.Id, x.Channel, x.Category, x.EventKey, x.Title,
                x.RecipientId, x.RecipientName, x.RecipientTarget, x.Status,
                x.ErrorMessage, x.ReferenceType, x.ReferenceId, x.TraceId, x.CreatedAtUtc))
            .ToListAsync(ct);

        return new PagedResult<MessageLogDto>(items, q.Page, q.PageSize, total);
    }

    public async Task<MessageLogSummaryDto> GetMessageSummaryAsync(DateTime sinceUtc, CancellationToken ct)
    {
        var recent = await db.MessageLogs.AsNoTracking()
            .Where(x => x.CreatedAtUtc >= sinceUtc)
            .Select(x => new { x.Channel, x.Status })
            .ToListAsync(ct);

        var byChannel = recent
            .GroupBy(x => x.Channel, StringComparer.OrdinalIgnoreCase)
            .Select(g => new LogTopCountDto(g.Key, g.Count()))
            .OrderByDescending(x => x.Count).ThenBy(x => x.Key, StringComparer.Ordinal)
            .ToList();

        return new MessageLogSummaryDto(
            Total24h: recent.Count,
            SentCount: recent.Count(x => x.Status == MessageLogStatuses.Sent),
            FailedCount: recent.Count(x => x.Status == MessageLogStatuses.Failed),
            WithdrawnCount: recent.Count(x => x.Status == MessageLogStatuses.Withdrawn),
            ByChannel: byChannel);
    }

    public async Task<PagedResult<EventLogDto>> ListEventsAsync(EventLogReadQuery q, CancellationToken ct)
    {
        var isRelational = db.Database.IsRelational();
        var query = db.EventLogs.AsNoTracking().AsQueryable();

        if (!string.IsNullOrWhiteSpace(q.EventType))
        {
            var et = q.EventType.Trim();
            query = query.Where(x => x.EventType == et);
        }

        if (!string.IsNullOrWhiteSpace(q.Direction))
        {
            var d = q.Direction.Trim();
            query = query.Where(x => x.Direction == d);
        }

        if (!string.IsNullOrWhiteSpace(q.Status))
        {
            var s = q.Status.Trim();
            query = query.Where(x => x.Status == s);
        }

        if (!string.IsNullOrWhiteSpace(q.EventName))
        {
            var raw = q.EventName.Trim();
            query = isRelational
                ? query.Where(x => EF.Functions.ILike(x.EventName, SearchPattern.ContainsLiteral(raw), "!"))
                : query.Where(x => x.EventName.Contains(raw, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(q.SourceModule))
        {
            var raw = q.SourceModule.Trim();
            query = isRelational
                ? query.Where(x => x.SourceModule != null && EF.Functions.ILike(x.SourceModule, SearchPattern.ContainsLiteral(raw), "!"))
                : query.Where(x => x.SourceModule != null && x.SourceModule.Contains(raw, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(q.TraceId))
        {
            var tid = q.TraceId.Trim();
            query = query.Where(x => x.TraceId == tid || x.CorrelationId == tid);
        }

        if (q.FromUtc.HasValue) query = query.Where(x => x.CreatedAtUtc >= q.FromUtc.Value);
        if (q.ToUtc.HasValue) query = query.Where(x => x.CreatedAtUtc <= q.ToUtc.Value);

        var total = await query.CountAsync(ct);
        var items = await query
            .OrderByDescending(x => x.CreatedAtUtc)
            .ThenByDescending(x => x.Id)
            .Skip((q.Page - 1) * q.PageSize)
            .Take(q.PageSize)
            .Select(x => new EventLogDto(
                x.Id, x.EventType, x.EventName, x.Direction, x.SourceModule, x.HandlerName,
                x.Status, x.DurationMs, x.RetryCount, x.PayloadJson, x.ErrorMessage,
                x.CorrelationId, x.TraceId, x.CreatedAtUtc))
            .ToListAsync(ct);

        return new PagedResult<EventLogDto>(items, q.Page, q.PageSize, total);
    }

    public async Task<EventLogSummaryDto> GetEventSummaryAsync(DateTime sinceUtc, CancellationToken ct)
    {
        var recent = await db.EventLogs.AsNoTracking()
            .Where(x => x.CreatedAtUtc >= sinceUtc)
            .Select(x => new { x.EventType, x.Status })
            .ToListAsync(ct);

        return new EventLogSummaryDto(
            Total24h: recent.Count,
            SucceededCount: recent.Count(x => x.Status == EventLogStatuses.Succeeded),
            FailedCount: recent.Count(x => x.Status == EventLogStatuses.Failed),
            IntegrationEventCount: recent.Count(x => x.EventType == EventLogTypes.IntegrationEvent),
            JobEventCount: recent.Count(x => x.EventType is EventLogTypes.BackgroundJob or EventLogTypes.RecurringJob));
    }

    public async Task<PagedResult<FileLogDto>> ListFilesAsync(FileLogReadQuery q, CancellationToken ct)
    {
        var isRelational = db.Database.IsRelational();
        var query = db.FileLogs.AsNoTracking().AsQueryable();

        if (!string.IsNullOrWhiteSpace(q.Action))
        {
            var a = q.Action.Trim();
            query = query.Where(x => x.Action == a);
        }

        if (!string.IsNullOrWhiteSpace(q.Outcome))
        {
            var o = q.Outcome.Trim();
            query = query.Where(x => x.Outcome == o);
        }

        if (!string.IsNullOrWhiteSpace(q.FileName))
        {
            var raw = q.FileName.Trim();
            query = isRelational
                ? query.Where(x => EF.Functions.ILike(x.OriginalFileName, SearchPattern.ContainsLiteral(raw), "!"))
                : query.Where(x => x.OriginalFileName.Contains(raw, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(q.Purpose))
        {
            var pFilter = q.Purpose.Trim();
            query = query.Where(x => x.Purpose == pFilter);
        }

        if (!string.IsNullOrWhiteSpace(q.ActorName))
        {
            var raw = q.ActorName.Trim();
            query = isRelational
                ? query.Where(x => x.ActorName != null && EF.Functions.ILike(x.ActorName, SearchPattern.ContainsLiteral(raw), "!"))
                : query.Where(x => x.ActorName != null && x.ActorName.Contains(raw, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(q.TraceId))
        {
            var tid = q.TraceId.Trim();
            query = query.Where(x => x.TraceId == tid);
        }

        if (q.FromUtc.HasValue) query = query.Where(x => x.CreatedAtUtc >= q.FromUtc.Value);
        if (q.ToUtc.HasValue) query = query.Where(x => x.CreatedAtUtc <= q.ToUtc.Value);

        var total = await query.CountAsync(ct);
        var items = await query
            .OrderByDescending(x => x.CreatedAtUtc)
            .ThenByDescending(x => x.Id)
            .Skip((q.Page - 1) * q.PageSize)
            .Take(q.PageSize)
            .Select(x => new FileLogDto(
                x.Id, x.FileId, x.OriginalFileName, x.ContentType, x.SizeBytes,
                x.Purpose, x.Action, x.Outcome, x.FailureCode, x.DurationMs,
                x.ActorId, x.ActorName, x.ClientIp, x.TraceId, x.CreatedAtUtc))
            .ToListAsync(ct);

        return new PagedResult<FileLogDto>(items, q.Page, q.PageSize, total);
    }

    public async Task<FileLogSummaryDto> GetFileSummaryAsync(DateTime sinceUtc, CancellationToken ct)
    {
        var recent = await db.FileLogs.AsNoTracking()
            .Where(x => x.CreatedAtUtc >= sinceUtc)
            .Select(x => new { x.Action, x.Outcome, x.SizeBytes })
            .ToListAsync(ct);

        return new FileLogSummaryDto(
            Total24h: recent.Count,
            UploadCount: recent.Count(x => x.Action == FileLogActions.Upload),
            DownloadCount: recent.Count(x => x.Action is FileLogActions.Download or FileLogActions.JobResultDownload),
            PreviewCount: recent.Count(x => x.Action == FileLogActions.Preview),
            FailedCount: recent.Count(x => x.Outcome != FileLogOutcomes.Success),
            TotalBytes24h: recent.Sum(x => x.SizeBytes));
    }

    public async Task<TraceTimelineDto> GetTraceTimelineAsync(TraceTimelineReadQuery query, CancellationToken ct)
    {
        var normalizedTraceId = query.NormalizedTraceId;
        var maxPerCategory = query.MaxPerCategory;
        var entries = new List<TraceTimelineEntryDto>();
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);

        var logins = await db.LoginLogs.AsNoTracking()
            .Where(x => x.TraceId == normalizedTraceId)
            .OrderBy(x => x.CreatedAtUtc).ThenBy(x => x.Id)
            .Take(maxPerCategory)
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
            .Where(x => x.TraceId == normalizedTraceId)
            .OrderBy(x => x.CreatedAtUtc).ThenBy(x => x.Id)
            .Take(maxPerCategory)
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
            .Where(x => x.TraceId == normalizedTraceId)
            .OrderBy(x => x.CreatedAtUtc).ThenBy(x => x.Id)
            .Take(maxPerCategory)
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
            .Where(x => x.TraceId == normalizedTraceId)
            .OrderBy(x => x.CreatedAtUtc).ThenBy(x => x.Id)
            .Take(maxPerCategory)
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
            .Where(x => x.TraceId == normalizedTraceId)
            .OrderBy(x => x.CreatedAtUtc).ThenBy(x => x.Id)
            .Take(maxPerCategory)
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
            .Where(x => x.TraceId == normalizedTraceId)
            .OrderBy(x => x.CreatedAtUtc).ThenBy(x => x.Id)
            .Take(maxPerCategory)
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
            .Where(x => x.TraceId == normalizedTraceId || x.CorrelationId == normalizedTraceId)
            .OrderBy(x => x.CreatedAtUtc).ThenBy(x => x.Id)
            .Take(maxPerCategory)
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
            .Where(x => x.TraceId == normalizedTraceId)
            .OrderBy(x => x.CreatedAtUtc).ThenBy(x => x.Id)
            .Take(maxPerCategory)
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

        return new TraceTimelineDto(normalizedTraceId, entries.Count, counts, entries);

        void AddCategory(string key, List<TraceTimelineEntryDto> list)
        {
            counts[key] = list.Count;
            entries.AddRange(list);
        }
    }
}
