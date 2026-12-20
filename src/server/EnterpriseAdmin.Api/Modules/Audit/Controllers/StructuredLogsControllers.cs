using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Common.Models;
using EnterpriseAdmin.Api.Common.Modules;
using EnterpriseAdmin.Api.Common.Security;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Audit.Dtos;
using EnterpriseAdmin.Api.Modules.Audit.Entities;
using EnterpriseAdmin.Api.Modules.Audit.Services;
using EnterpriseAdmin.Api.Modules.Permissions.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.Api.Modules.Audit.Controllers;

[ApiController]
[Asp.Versioning.ApiVersion(1.0)]
[Route("api/v{version:apiVersion}/logs/exceptions")]
[Authorize]
[ModuleOwner("audit")]
public sealed class ExceptionLogsController(
    AppDbContext dbContext,
    IAuthorizationScopeService authScope,
    TimeProvider? timeProvider = null) : ControllerBase
{
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    [HttpGet]
    [RequirePermission(AuditModule.Read)]
    public async Task<ActionResult<PagedResult<ExceptionLogDto>>> List(
        [FromQuery] int? page,
        [FromQuery] int? pageSize,
        [FromQuery] string? source,
        [FromQuery] string? exceptionType,
        [FromQuery] string? path,
        [FromQuery] int? statusCode,
        [FromQuery] string? traceId,
        [FromQuery] DateTime? fromUtc,
        [FromQuery] DateTime? toUtc,
        CancellationToken ct)
    {
        await authScope.RequirePermissionAndScopeAsync(User.GetRequiredUserId(), AuditModule.Read, ct);
        var (normalizedFrom, normalizedTo) = AuditQueryFilter.ValidateAndNormalizeRange(fromUtc, toUtc, _timeProvider.GetUtcNow().UtcDateTime);
        var (p, ps) = PaginationHelper.Normalize(page, pageSize);
        var isRelational = dbContext.Database.IsRelational();

        var query = dbContext.ExceptionLogs.AsNoTracking().AsQueryable();

        if (!string.IsNullOrWhiteSpace(source))
        {
            var s = source.Trim();
            query = query.Where(x => x.Source == s);
        }

        if (!string.IsNullOrWhiteSpace(exceptionType))
        {
            var raw = exceptionType.Trim();
            query = isRelational
                ? query.Where(x => EF.Functions.ILike(x.ExceptionType, SearchPattern.ContainsLiteral(raw), "!"))
                : query.Where(x => x.ExceptionType.Contains(raw, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(path))
        {
            var raw = path.Trim();
            query = isRelational
                ? query.Where(x => x.RequestPath != null && EF.Functions.ILike(x.RequestPath, SearchPattern.ContainsLiteral(raw), "!"))
                : query.Where(x => x.RequestPath != null && x.RequestPath.Contains(raw, StringComparison.OrdinalIgnoreCase));
        }

        if (statusCode.HasValue)
        {
            query = query.Where(x => x.StatusCode == statusCode.Value);
        }

        if (!string.IsNullOrWhiteSpace(traceId))
        {
            var tid = traceId.Trim();
            query = query.Where(x => x.TraceId == tid);
        }

        if (normalizedFrom.HasValue) query = query.Where(x => x.CreatedAtUtc >= normalizedFrom.Value);
        if (normalizedTo.HasValue) query = query.Where(x => x.CreatedAtUtc <= normalizedTo.Value);

        var total = await query.CountAsync(ct);
        var items = await query
            .OrderByDescending(x => x.CreatedAtUtc)
            .ThenByDescending(x => x.Id)
            .Skip((p - 1) * ps)
            .Take(ps)
            .Select(x => new ExceptionLogDto(
                x.Id, x.TraceId, x.Source, x.Severity, x.HttpMethod, x.RequestPath, x.QueryString,
                x.StatusCode, x.ErrorCode, x.ExceptionType, x.Message, x.StackTrace,
                x.ActorId, x.ActorName, x.ClientIp, x.UserAgent, x.CreatedAtUtc))
            .ToListAsync(ct);

        return Ok(new PagedResult<ExceptionLogDto>(items, p, ps, total));
    }

    [HttpGet("summary")]
    [RequirePermission(AuditModule.Read)]
    public async Task<ActionResult<ExceptionLogSummaryDto>> GetSummary(CancellationToken ct)
    {
        await authScope.RequirePermissionAndScopeAsync(User.GetRequiredUserId(), AuditModule.Read, ct);
        var sinceUtc = _timeProvider.GetUtcNow().UtcDateTime.AddHours(-24);

        var recent = await dbContext.ExceptionLogs.AsNoTracking()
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

        return Ok(new ExceptionLogSummaryDto(
            Total24h: recent.Count,
            ServerError5xxCount: recent.Count(x => x.StatusCode >= 500),
            BackgroundFailureCount: recent.Count(x => x.Source is ExceptionLogSources.Hangfire or ExceptionLogSources.Cap),
            UniqueExceptionTypeCount: recent.Select(x => x.ExceptionType).Distinct(StringComparer.OrdinalIgnoreCase).Count(),
            TopExceptionTypes: topTypes,
            TopPaths: topPaths));
    }

    [HttpGet("{id:guid}")]
    [RequirePermission(AuditModule.Read)]
    public async Task<ActionResult<ExceptionLogDto>> GetById(Guid id, CancellationToken ct)
    {
        await authScope.RequirePermissionAndScopeAsync(User.GetRequiredUserId(), AuditModule.Read, ct);
        var x = await dbContext.ExceptionLogs.AsNoTracking().FirstOrDefaultAsync(e => e.Id == id, ct)
            ?? throw ApiException.NotFound("EXCEPTION_LOG_NOT_FOUND", "异常日志记录不存在");

        return Ok(new ExceptionLogDto(
            x.Id, x.TraceId, x.Source, x.Severity, x.HttpMethod, x.RequestPath, x.QueryString,
            x.StatusCode, x.ErrorCode, x.ExceptionType, x.Message, x.StackTrace,
            x.ActorId, x.ActorName, x.ClientIp, x.UserAgent, x.CreatedAtUtc));
    }
}

[ApiController]
[Asp.Versioning.ApiVersion(1.0)]
[Route("api/v{version:apiVersion}/logs/diffs")]
[Authorize]
[ModuleOwner("audit")]
public sealed class DiffLogsController(
    AppDbContext dbContext,
    IAuthorizationScopeService authScope,
    TimeProvider? timeProvider = null) : ControllerBase
{
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    [HttpGet]
    [RequirePermission(AuditModule.Read)]
    public async Task<ActionResult<PagedResult<DataDiffLogDto>>> List(
        [FromQuery] int? page,
        [FromQuery] int? pageSize,
        [FromQuery] string? entityType,
        [FromQuery] string? entityId,
        [FromQuery] string? operation,
        [FromQuery] string? actorName,
        [FromQuery] string? traceId,
        [FromQuery] DateTime? fromUtc,
        [FromQuery] DateTime? toUtc,
        CancellationToken ct)
    {
        await authScope.RequirePermissionAndScopeAsync(User.GetRequiredUserId(), AuditModule.Read, ct);
        var (normalizedFrom, normalizedTo) = AuditQueryFilter.ValidateAndNormalizeRange(fromUtc, toUtc, _timeProvider.GetUtcNow().UtcDateTime);
        var (p, ps) = PaginationHelper.Normalize(page, pageSize);
        var isRelational = dbContext.Database.IsRelational();

        var query = dbContext.DataDiffLogs.AsNoTracking().AsQueryable();

        if (!string.IsNullOrWhiteSpace(entityType))
        {
            var raw = entityType.Trim();
            query = isRelational
                ? query.Where(x => EF.Functions.ILike(x.EntityType, SearchPattern.ContainsLiteral(raw), "!")
                    || EF.Functions.ILike(x.TableName, SearchPattern.ContainsLiteral(raw), "!"))
                : query.Where(x => x.EntityType.Contains(raw, StringComparison.OrdinalIgnoreCase)
                    || x.TableName.Contains(raw, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(entityId))
        {
            var eid = entityId.Trim();
            query = query.Where(x => x.EntityId == eid);
        }

        if (!string.IsNullOrWhiteSpace(operation))
        {
            var op = operation.Trim();
            query = query.Where(x => x.Operation == op);
        }

        if (!string.IsNullOrWhiteSpace(actorName))
        {
            var raw = actorName.Trim();
            query = isRelational
                ? query.Where(x => x.ActorName != null && EF.Functions.ILike(x.ActorName, SearchPattern.ContainsLiteral(raw), "!"))
                : query.Where(x => x.ActorName != null && x.ActorName.Contains(raw, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(traceId))
        {
            var tid = traceId.Trim();
            query = query.Where(x => x.TraceId == tid);
        }

        if (normalizedFrom.HasValue) query = query.Where(x => x.CreatedAtUtc >= normalizedFrom.Value);
        if (normalizedTo.HasValue) query = query.Where(x => x.CreatedAtUtc <= normalizedTo.Value);

        var total = await query.CountAsync(ct);
        var items = await query
            .OrderByDescending(x => x.CreatedAtUtc)
            .ThenByDescending(x => x.Id)
            .Skip((p - 1) * ps)
            .Take(ps)
            .Select(x => new DataDiffLogDto(
                x.Id, x.EntityType, x.TableName, x.EntityId, x.Operation,
                x.ChangedFieldCount, x.ChangesJson, x.ActorId, x.ActorName,
                x.ClientIp, x.TraceId, x.CreatedAtUtc))
            .ToListAsync(ct);

        return Ok(new PagedResult<DataDiffLogDto>(items, p, ps, total));
    }

    [HttpGet("{id:guid}")]
    [RequirePermission(AuditModule.Read)]
    public async Task<ActionResult<DataDiffLogDto>> GetById(Guid id, CancellationToken ct)
    {
        await authScope.RequirePermissionAndScopeAsync(User.GetRequiredUserId(), AuditModule.Read, ct);
        var x = await dbContext.DataDiffLogs.AsNoTracking().FirstOrDefaultAsync(e => e.Id == id, ct)
            ?? throw ApiException.NotFound("DIFF_LOG_NOT_FOUND", "差异日志记录不存在");

        return Ok(new DataDiffLogDto(
            x.Id, x.EntityType, x.TableName, x.EntityId, x.Operation,
            x.ChangedFieldCount, x.ChangesJson, x.ActorId, x.ActorName,
            x.ClientIp, x.TraceId, x.CreatedAtUtc));
    }
}

[ApiController]
[Asp.Versioning.ApiVersion(1.0)]
[Route("api/v{version:apiVersion}/logs/requests")]
[Authorize]
[ModuleOwner("audit")]
public sealed class RequestLogsController(
    AppDbContext dbContext,
    IAuthorizationScopeService authScope,
    TimeProvider? timeProvider = null) : ControllerBase
{
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    [HttpGet]
    [RequirePermission(AuditModule.Read)]
    public async Task<ActionResult<PagedResult<RequestLogDto>>> List(
        [FromQuery] int? page,
        [FromQuery] int? pageSize,
        [FromQuery] string? method,
        [FromQuery] string? path,
        [FromQuery] string? statusClass,
        [FromQuery] bool? slowOnly,
        [FromQuery] string? actorName,
        [FromQuery] string? clientIp,
        [FromQuery] string? traceId,
        [FromQuery] DateTime? fromUtc,
        [FromQuery] DateTime? toUtc,
        CancellationToken ct)
    {
        await authScope.RequirePermissionAndScopeAsync(User.GetRequiredUserId(), AuditModule.Read, ct);
        var (normalizedFrom, normalizedTo) = AuditQueryFilter.ValidateAndNormalizeRange(fromUtc, toUtc, _timeProvider.GetUtcNow().UtcDateTime);
        var (p, ps) = PaginationHelper.Normalize(page, pageSize);
        var isRelational = dbContext.Database.IsRelational();

        var query = dbContext.RequestLogs.AsNoTracking().AsQueryable();

        if (!string.IsNullOrWhiteSpace(method))
        {
            var m = method.Trim().ToUpperInvariant();
            query = query.Where(x => x.HttpMethod == m);
        }

        if (!string.IsNullOrWhiteSpace(path))
        {
            var raw = path.Trim();
            query = isRelational
                ? query.Where(x => EF.Functions.ILike(x.RequestPath, SearchPattern.ContainsLiteral(raw), "!")
                    || (x.RouteTemplate != null && EF.Functions.ILike(x.RouteTemplate, SearchPattern.ContainsLiteral(raw), "!")))
                : query.Where(x => x.RequestPath.Contains(raw, StringComparison.OrdinalIgnoreCase)
                    || (x.RouteTemplate != null && x.RouteTemplate.Contains(raw, StringComparison.OrdinalIgnoreCase)));
        }

        if (!string.IsNullOrWhiteSpace(statusClass))
        {
            query = statusClass.Trim().ToLowerInvariant() switch
            {
                "2xx" => query.Where(x => x.StatusCode >= 200 && x.StatusCode < 300),
                "3xx" => query.Where(x => x.StatusCode >= 300 && x.StatusCode < 400),
                "4xx" => query.Where(x => x.StatusCode >= 400 && x.StatusCode < 500),
                "5xx" => query.Where(x => x.StatusCode >= 500),
                _ => int.TryParse(statusClass.Trim(), out var exact) ? query.Where(x => x.StatusCode == exact) : query
            };
        }

        if (slowOnly == true)
        {
            query = query.Where(x => x.IsSlow);
        }

        if (!string.IsNullOrWhiteSpace(actorName))
        {
            var raw = actorName.Trim();
            query = isRelational
                ? query.Where(x => x.ActorName != null && EF.Functions.ILike(x.ActorName, SearchPattern.ContainsLiteral(raw), "!"))
                : query.Where(x => x.ActorName != null && x.ActorName.Contains(raw, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(clientIp))
        {
            var ip = clientIp.Trim();
            query = query.Where(x => x.ClientIp != null && x.ClientIp.StartsWith(ip));
        }

        if (!string.IsNullOrWhiteSpace(traceId))
        {
            var tid = traceId.Trim();
            query = query.Where(x => x.TraceId == tid);
        }

        if (normalizedFrom.HasValue) query = query.Where(x => x.CreatedAtUtc >= normalizedFrom.Value);
        if (normalizedTo.HasValue) query = query.Where(x => x.CreatedAtUtc <= normalizedTo.Value);

        var total = await query.CountAsync(ct);
        var items = await query
            .OrderByDescending(x => x.CreatedAtUtc)
            .ThenByDescending(x => x.Id)
            .Skip((p - 1) * ps)
            .Take(ps)
            .Select(x => new RequestLogDto(
                x.Id, x.TraceId, x.HttpMethod, x.RequestPath, x.RouteTemplate, x.QueryString,
                x.StatusCode, x.DurationMs, x.IsSlow, x.RequestBytes, x.ResponseBytes,
                x.ActorId, x.ActorName, x.ClientIp, x.Browser, x.OperatingSystem, x.CreatedAtUtc))
            .ToListAsync(ct);

        return Ok(new PagedResult<RequestLogDto>(items, p, ps, total));
    }

    [HttpGet("summary")]
    [RequirePermission(AuditModule.Read)]
    public async Task<ActionResult<RequestLogSummaryDto>> GetSummary(CancellationToken ct)
    {
        await authScope.RequirePermissionAndScopeAsync(User.GetRequiredUserId(), AuditModule.Read, ct);
        var sinceUtc = _timeProvider.GetUtcNow().UtcDateTime.AddHours(-24);

        var recent = await dbContext.RequestLogs.AsNoTracking()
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

        return Ok(new RequestLogSummaryDto(
            Total24h: recent.Count,
            SlowCount: recent.Count(x => x.IsSlow),
            ClientError4xxCount: recent.Count(x => x.StatusCode >= 400 && x.StatusCode < 500),
            ServerError5xxCount: recent.Count(x => x.StatusCode >= 500),
            AvgDurationMs: avgMs,
            TopSlowRoutes: topSlowRoutes));
    }
}

[ApiController]
[Asp.Versioning.ApiVersion(1.0)]
[Route("api/v{version:apiVersion}/logs/messages")]
[Authorize]
[ModuleOwner("audit")]
public sealed class MessageLogsController(
    AppDbContext dbContext,
    IAuthorizationScopeService authScope,
    TimeProvider? timeProvider = null) : ControllerBase
{
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    [HttpGet]
    [RequirePermission(AuditModule.Read)]
    public async Task<ActionResult<PagedResult<MessageLogDto>>> List(
        [FromQuery] int? page,
        [FromQuery] int? pageSize,
        [FromQuery] string? channel,
        [FromQuery] string? status,
        [FromQuery] string? category,
        [FromQuery] string? keyword,
        [FromQuery] string? traceId,
        [FromQuery] DateTime? fromUtc,
        [FromQuery] DateTime? toUtc,
        CancellationToken ct)
    {
        await authScope.RequirePermissionAndScopeAsync(User.GetRequiredUserId(), AuditModule.Read, ct);
        var (normalizedFrom, normalizedTo) = AuditQueryFilter.ValidateAndNormalizeRange(fromUtc, toUtc, _timeProvider.GetUtcNow().UtcDateTime);
        var (p, ps) = PaginationHelper.Normalize(page, pageSize);
        var isRelational = dbContext.Database.IsRelational();

        var query = dbContext.MessageLogs.AsNoTracking().AsQueryable();

        if (!string.IsNullOrWhiteSpace(channel))
        {
            var c = channel.Trim();
            query = query.Where(x => x.Channel == c);
        }

        if (!string.IsNullOrWhiteSpace(status))
        {
            var s = status.Trim();
            query = query.Where(x => x.Status == s);
        }

        if (!string.IsNullOrWhiteSpace(category))
        {
            var cat = category.Trim();
            query = query.Where(x => x.Category == cat);
        }

        if (!string.IsNullOrWhiteSpace(keyword))
        {
            var raw = keyword.Trim();
            query = isRelational
                ? query.Where(x => EF.Functions.ILike(x.Title, SearchPattern.ContainsLiteral(raw), "!")
                    || (x.RecipientName != null && EF.Functions.ILike(x.RecipientName, SearchPattern.ContainsLiteral(raw), "!"))
                    || (x.RecipientTarget != null && EF.Functions.ILike(x.RecipientTarget, SearchPattern.ContainsLiteral(raw), "!")))
                : query.Where(x => x.Title.Contains(raw, StringComparison.OrdinalIgnoreCase)
                    || (x.RecipientName != null && x.RecipientName.Contains(raw, StringComparison.OrdinalIgnoreCase))
                    || (x.RecipientTarget != null && x.RecipientTarget.Contains(raw, StringComparison.OrdinalIgnoreCase)));
        }

        if (!string.IsNullOrWhiteSpace(traceId))
        {
            var tid = traceId.Trim();
            query = query.Where(x => x.TraceId == tid);
        }

        if (normalizedFrom.HasValue) query = query.Where(x => x.CreatedAtUtc >= normalizedFrom.Value);
        if (normalizedTo.HasValue) query = query.Where(x => x.CreatedAtUtc <= normalizedTo.Value);

        var total = await query.CountAsync(ct);
        var items = await query
            .OrderByDescending(x => x.CreatedAtUtc)
            .ThenByDescending(x => x.Id)
            .Skip((p - 1) * ps)
            .Take(ps)
            .Select(x => new MessageLogDto(
                x.Id, x.Channel, x.Category, x.EventKey, x.Title,
                x.RecipientId, x.RecipientName, x.RecipientTarget, x.Status,
                x.ErrorMessage, x.ReferenceType, x.ReferenceId, x.TraceId, x.CreatedAtUtc))
            .ToListAsync(ct);

        return Ok(new PagedResult<MessageLogDto>(items, p, ps, total));
    }

    [HttpGet("summary")]
    [RequirePermission(AuditModule.Read)]
    public async Task<ActionResult<MessageLogSummaryDto>> GetSummary(CancellationToken ct)
    {
        await authScope.RequirePermissionAndScopeAsync(User.GetRequiredUserId(), AuditModule.Read, ct);
        var sinceUtc = _timeProvider.GetUtcNow().UtcDateTime.AddHours(-24);

        var recent = await dbContext.MessageLogs.AsNoTracking()
            .Where(x => x.CreatedAtUtc >= sinceUtc)
            .Select(x => new { x.Channel, x.Status })
            .ToListAsync(ct);

        var byChannel = recent
            .GroupBy(x => x.Channel, StringComparer.OrdinalIgnoreCase)
            .Select(g => new LogTopCountDto(g.Key, g.Count()))
            .OrderByDescending(x => x.Count).ThenBy(x => x.Key, StringComparer.Ordinal)
            .ToList();

        return Ok(new MessageLogSummaryDto(
            Total24h: recent.Count,
            SentCount: recent.Count(x => x.Status == MessageLogStatuses.Sent),
            FailedCount: recent.Count(x => x.Status == MessageLogStatuses.Failed),
            WithdrawnCount: recent.Count(x => x.Status == MessageLogStatuses.Withdrawn),
            ByChannel: byChannel));
    }
}

[ApiController]
[Asp.Versioning.ApiVersion(1.0)]
[Route("api/v{version:apiVersion}/logs/events")]
[Authorize]
[ModuleOwner("audit")]
public sealed class EventLogsController(
    AppDbContext dbContext,
    IAuthorizationScopeService authScope,
    TimeProvider? timeProvider = null) : ControllerBase
{
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    [HttpGet]
    [RequirePermission(AuditModule.Read)]
    public async Task<ActionResult<PagedResult<EventLogDto>>> List(
        [FromQuery] int? page,
        [FromQuery] int? pageSize,
        [FromQuery] string? eventType,
        [FromQuery] string? direction,
        [FromQuery] string? status,
        [FromQuery] string? eventName,
        [FromQuery] string? sourceModule,
        [FromQuery] string? traceId,
        [FromQuery] DateTime? fromUtc,
        [FromQuery] DateTime? toUtc,
        CancellationToken ct)
    {
        await authScope.RequirePermissionAndScopeAsync(User.GetRequiredUserId(), AuditModule.Read, ct);
        var (normalizedFrom, normalizedTo) = AuditQueryFilter.ValidateAndNormalizeRange(fromUtc, toUtc, _timeProvider.GetUtcNow().UtcDateTime);
        var (p, ps) = PaginationHelper.Normalize(page, pageSize);
        var isRelational = dbContext.Database.IsRelational();

        var query = dbContext.EventLogs.AsNoTracking().AsQueryable();

        if (!string.IsNullOrWhiteSpace(eventType))
        {
            var et = eventType.Trim();
            query = query.Where(x => x.EventType == et);
        }

        if (!string.IsNullOrWhiteSpace(direction))
        {
            var d = direction.Trim();
            query = query.Where(x => x.Direction == d);
        }

        if (!string.IsNullOrWhiteSpace(status))
        {
            var s = status.Trim();
            query = query.Where(x => x.Status == s);
        }

        if (!string.IsNullOrWhiteSpace(eventName))
        {
            var raw = eventName.Trim();
            query = isRelational
                ? query.Where(x => EF.Functions.ILike(x.EventName, SearchPattern.ContainsLiteral(raw), "!"))
                : query.Where(x => x.EventName.Contains(raw, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(sourceModule))
        {
            var raw = sourceModule.Trim();
            query = isRelational
                ? query.Where(x => x.SourceModule != null && EF.Functions.ILike(x.SourceModule, SearchPattern.ContainsLiteral(raw), "!"))
                : query.Where(x => x.SourceModule != null && x.SourceModule.Contains(raw, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(traceId))
        {
            var tid = traceId.Trim();
            query = query.Where(x => x.TraceId == tid || x.CorrelationId == tid);
        }

        if (normalizedFrom.HasValue) query = query.Where(x => x.CreatedAtUtc >= normalizedFrom.Value);
        if (normalizedTo.HasValue) query = query.Where(x => x.CreatedAtUtc <= normalizedTo.Value);

        var total = await query.CountAsync(ct);
        var items = await query
            .OrderByDescending(x => x.CreatedAtUtc)
            .ThenByDescending(x => x.Id)
            .Skip((p - 1) * ps)
            .Take(ps)
            .Select(x => new EventLogDto(
                x.Id, x.EventType, x.EventName, x.Direction, x.SourceModule, x.HandlerName,
                x.Status, x.DurationMs, x.RetryCount, x.PayloadJson, x.ErrorMessage,
                x.CorrelationId, x.TraceId, x.CreatedAtUtc))
            .ToListAsync(ct);

        return Ok(new PagedResult<EventLogDto>(items, p, ps, total));
    }

    [HttpGet("summary")]
    [RequirePermission(AuditModule.Read)]
    public async Task<ActionResult<EventLogSummaryDto>> GetSummary(CancellationToken ct)
    {
        await authScope.RequirePermissionAndScopeAsync(User.GetRequiredUserId(), AuditModule.Read, ct);
        var sinceUtc = _timeProvider.GetUtcNow().UtcDateTime.AddHours(-24);

        var recent = await dbContext.EventLogs.AsNoTracking()
            .Where(x => x.CreatedAtUtc >= sinceUtc)
            .Select(x => new { x.EventType, x.Status })
            .ToListAsync(ct);

        return Ok(new EventLogSummaryDto(
            Total24h: recent.Count,
            SucceededCount: recent.Count(x => x.Status == EventLogStatuses.Succeeded),
            FailedCount: recent.Count(x => x.Status == EventLogStatuses.Failed),
            IntegrationEventCount: recent.Count(x => x.EventType == EventLogTypes.IntegrationEvent),
            JobEventCount: recent.Count(x => x.EventType is EventLogTypes.BackgroundJob or EventLogTypes.RecurringJob)));
    }
}

[ApiController]
[Asp.Versioning.ApiVersion(1.0)]
[Route("api/v{version:apiVersion}/logs/files")]
[Authorize]
[ModuleOwner("audit")]
public sealed class FileLogsController(
    AppDbContext dbContext,
    IAuthorizationScopeService authScope,
    TimeProvider? timeProvider = null) : ControllerBase
{
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    [HttpGet]
    [RequirePermission(AuditModule.Read)]
    public async Task<ActionResult<PagedResult<FileLogDto>>> List(
        [FromQuery] int? page,
        [FromQuery] int? pageSize,
        [FromQuery] string? action,
        [FromQuery] string? outcome,
        [FromQuery] string? fileName,
        [FromQuery] string? purpose,
        [FromQuery] string? actorName,
        [FromQuery] string? traceId,
        [FromQuery] DateTime? fromUtc,
        [FromQuery] DateTime? toUtc,
        CancellationToken ct)
    {
        await authScope.RequirePermissionAndScopeAsync(User.GetRequiredUserId(), AuditModule.Read, ct);
        var (normalizedFrom, normalizedTo) = AuditQueryFilter.ValidateAndNormalizeRange(fromUtc, toUtc, _timeProvider.GetUtcNow().UtcDateTime);
        var (p, ps) = PaginationHelper.Normalize(page, pageSize);
        var isRelational = dbContext.Database.IsRelational();

        var query = dbContext.FileLogs.AsNoTracking().AsQueryable();

        if (!string.IsNullOrWhiteSpace(action))
        {
            var a = action.Trim();
            query = query.Where(x => x.Action == a);
        }

        if (!string.IsNullOrWhiteSpace(outcome))
        {
            var o = outcome.Trim();
            query = query.Where(x => x.Outcome == o);
        }

        if (!string.IsNullOrWhiteSpace(fileName))
        {
            var raw = fileName.Trim();
            query = isRelational
                ? query.Where(x => EF.Functions.ILike(x.OriginalFileName, SearchPattern.ContainsLiteral(raw), "!"))
                : query.Where(x => x.OriginalFileName.Contains(raw, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(purpose))
        {
            var pFilter = purpose.Trim();
            query = query.Where(x => x.Purpose == pFilter);
        }

        if (!string.IsNullOrWhiteSpace(actorName))
        {
            var raw = actorName.Trim();
            query = isRelational
                ? query.Where(x => x.ActorName != null && EF.Functions.ILike(x.ActorName, SearchPattern.ContainsLiteral(raw), "!"))
                : query.Where(x => x.ActorName != null && x.ActorName.Contains(raw, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(traceId))
        {
            var tid = traceId.Trim();
            query = query.Where(x => x.TraceId == tid);
        }

        if (normalizedFrom.HasValue) query = query.Where(x => x.CreatedAtUtc >= normalizedFrom.Value);
        if (normalizedTo.HasValue) query = query.Where(x => x.CreatedAtUtc <= normalizedTo.Value);

        var total = await query.CountAsync(ct);
        var items = await query
            .OrderByDescending(x => x.CreatedAtUtc)
            .ThenByDescending(x => x.Id)
            .Skip((p - 1) * ps)
            .Take(ps)
            .Select(x => new FileLogDto(
                x.Id, x.FileId, x.OriginalFileName, x.ContentType, x.SizeBytes,
                x.Purpose, x.Action, x.Outcome, x.FailureCode, x.DurationMs,
                x.ActorId, x.ActorName, x.ClientIp, x.TraceId, x.CreatedAtUtc))
            .ToListAsync(ct);

        return Ok(new PagedResult<FileLogDto>(items, p, ps, total));
    }

    [HttpGet("summary")]
    [RequirePermission(AuditModule.Read)]
    public async Task<ActionResult<FileLogSummaryDto>> GetSummary(CancellationToken ct)
    {
        await authScope.RequirePermissionAndScopeAsync(User.GetRequiredUserId(), AuditModule.Read, ct);
        var sinceUtc = _timeProvider.GetUtcNow().UtcDateTime.AddHours(-24);

        var recent = await dbContext.FileLogs.AsNoTracking()
            .Where(x => x.CreatedAtUtc >= sinceUtc)
            .Select(x => new { x.Action, x.Outcome, x.SizeBytes })
            .ToListAsync(ct);

        return Ok(new FileLogSummaryDto(
            Total24h: recent.Count,
            UploadCount: recent.Count(x => x.Action == FileLogActions.Upload),
            DownloadCount: recent.Count(x => x.Action is FileLogActions.Download or FileLogActions.JobResultDownload),
            PreviewCount: recent.Count(x => x.Action == FileLogActions.Preview),
            FailedCount: recent.Count(x => x.Outcome != FileLogOutcomes.Success),
            TotalBytes24h: recent.Sum(x => x.SizeBytes)));
    }
}

[ApiController]
[Asp.Versioning.ApiVersion(1.0)]
[Route("api/v{version:apiVersion}/logs/trace")]
[Authorize]
[ModuleOwner("audit")]
public sealed class TraceLogsController(
    TraceTimelineService timelineService,
    IAuthorizationScopeService authScope) : ControllerBase
{
    [HttpGet("{traceId}")]
    [RequirePermission(AuditModule.Read)]
    public async Task<ActionResult<TraceTimelineDto>> GetByTraceId(string traceId, CancellationToken ct)
    {
        await authScope.RequirePermissionAndScopeAsync(User.GetRequiredUserId(), AuditModule.Read, ct);
        return Ok(await timelineService.GetByTraceIdAsync(traceId, ct));
    }
}
