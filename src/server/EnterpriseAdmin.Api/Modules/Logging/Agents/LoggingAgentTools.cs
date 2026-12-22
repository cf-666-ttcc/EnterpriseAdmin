using System.ComponentModel;
using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using EnterpriseAdmin.Agents.Contracts;
using EnterpriseAdmin.Agents.Security;
using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Logging.Api;
using EnterpriseAdmin.Api.Modules.Logging.Contracts;
using EnterpriseAdmin.Api.Modules.Logging.Infrastructure.Queries;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;

namespace EnterpriseAdmin.Api.Modules.Logging.Agents;

public sealed class LoggingAgentTools(
    AppDbContext db,
    IAuthorizationScopeService authScope,
    LogCorrelationService correlationService,
    TimeProvider clock) : IAgentOpsLogReader
{
    private static readonly JsonSerializerOptions CompactJson = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public async Task<string> GetLogHealthSummaryAsync(
        IAgentUserContext user,
        int lookbackHours,
        long slowRequestThresholdMs,
        CancellationToken ct)
    {
        if (!await HasLivePermissionAsync(user.UserId, LoggingModule.Read, ct))
        {
            return $"Access denied: missing required permission '{LoggingModule.Read}'.";
        }

        var clampedHours = Math.Clamp(lookbackHours, 1, 7 * 24);
        var clampedSlowMs = Math.Clamp(slowRequestThresholdMs, 100, 60_000);
        var utcNow = clock.GetUtcNow().UtcDateTime;
        var sinceUtc = utcNow.AddHours(-clampedHours);

        var accessTotal = await db.AccessLogs.AsNoTracking().CountAsync(x => x.CreatedAtUtc >= sinceUtc, ct);
        var access5xx = await db.AccessLogs.AsNoTracking().CountAsync(x => x.CreatedAtUtc >= sinceUtc && x.StatusCode >= 500, ct);
        var access4xx = await db.AccessLogs.AsNoTracking().CountAsync(x => x.CreatedAtUtc >= sinceUtc && x.StatusCode >= 400 && x.StatusCode < 500, ct);
        var accessSlow = await db.AccessLogs.AsNoTracking().CountAsync(x => x.CreatedAtUtc >= sinceUtc && x.DurationMs >= clampedSlowMs, ct);

        var opTotal = await db.OperationLogs.AsNoTracking().CountAsync(x => x.CreatedAtUtc >= sinceUtc, ct);
        var opDenied = await db.OperationLogs.AsNoTracking().CountAsync(x => x.CreatedAtUtc >= sinceUtc && x.Outcome == OperationOutcomes.Denied, ct);
        var opFailed = await db.OperationLogs.AsNoTracking().CountAsync(x => x.CreatedAtUtc >= sinceUtc && x.Outcome == OperationOutcomes.Failure, ct);

        var authTotal = await db.AuthLogs.AsNoTracking().CountAsync(x => x.CreatedAtUtc >= sinceUtc, ct);
        var authFailed = await db.AuthLogs.AsNoTracking().CountAsync(x => x.CreatedAtUtc >= sinceUtc && !x.IsSuccess, ct);

        var exceptionTotal = await db.ExceptionLogs.AsNoTracking().CountAsync(x => x.CreatedAtUtc >= sinceUtc, ct);
        var dataChangeTotal = await db.DataChangeLogs.AsNoTracking().CountAsync(x => x.CreatedAtUtc >= sinceUtc, ct);
        var fieldChangeTotal = await db.FieldChangeLogs.AsNoTracking().CountAsync(x => x.CreatedAtUtc >= sinceUtc, ct);
        var permChangeTotal = await db.PermissionChangeLogs.AsNoTracking().CountAsync(x => x.CreatedAtUtc >= sinceUtc, ct);

        var policyTotal = await db.PolicyHitLogs.AsNoTracking().CountAsync(x => x.CreatedAtUtc >= sinceUtc, ct);
        var policyDenied = await db.PolicyHitLogs.AsNoTracking().CountAsync(x => x.CreatedAtUtc >= sinceUtc && x.Decision == PolicyDecisions.Deny, ct);

        var outboundTotal = await db.OutboundHttpLogs.AsNoTracking().CountAsync(x => x.CreatedAtUtc >= sinceUtc, ct);
        var outboundFailed = await db.OutboundHttpLogs.AsNoTracking().CountAsync(x => x.CreatedAtUtc >= sinceUtc && !x.IsSuccess, ct);

        var sysEventTotal = await db.SystemEventLogs.AsNoTracking().CountAsync(x => x.CreatedAtUtc >= sinceUtc, ct);
        var sysEventFailed = await db.SystemEventLogs.AsNoTracking().CountAsync(x => x.CreatedAtUtc >= sinceUtc && x.Status == SystemEventStatuses.Failed, ct);

        var topExceptions = await db.ExceptionLogs.AsNoTracking()
            .Where(x => x.CreatedAtUtc >= sinceUtc)
            .GroupBy(x => new { x.ExceptionType, x.Source })
            .Select(g => new
            {
                g.Key.ExceptionType,
                g.Key.Source,
                Count = g.Count(),
                LatestAtUtc = g.Max(x => x.CreatedAtUtc)
            })
            .OrderByDescending(x => x.Count)
            .Take(5)
            .ToListAsync(ct);

        var topSlowRoutes = await db.AccessLogs.AsNoTracking()
            .Where(x => x.CreatedAtUtc >= sinceUtc && x.DurationMs >= clampedSlowMs)
            .GroupBy(x => new { x.HttpMethod, x.RequestPath })
            .Select(g => new
            {
                g.Key.HttpMethod,
                g.Key.RequestPath,
                Count = g.Count(),
                MaxDurationMs = g.Max(x => x.DurationMs)
            })
            .OrderByDescending(x => x.MaxDurationMs)
            .Take(5)
            .ToListAsync(ct);

        var topFailedAuthIps = await db.AuthLogs.AsNoTracking()
            .Where(x => x.CreatedAtUtc >= sinceUtc && !x.IsSuccess && x.ClientIp != null)
            .GroupBy(x => new { x.ClientIp, x.IpLocation })
            .Select(g => new
            {
                g.Key.ClientIp,
                g.Key.IpLocation,
                Count = g.Count()
            })
            .OrderByDescending(x => x.Count)
            .Take(5)
            .ToListAsync(ct);

        var topFailedSystemEvents = await db.SystemEventLogs.AsNoTracking()
            .Where(x => x.CreatedAtUtc >= sinceUtc && x.Status == SystemEventStatuses.Failed)
            .GroupBy(x => new { x.EventCategory, x.EventName })
            .Select(g => new
            {
                g.Key.EventCategory,
                g.Key.EventName,
                Count = g.Count(),
                LatestAtUtc = g.Max(x => x.CreatedAtUtc)
            })
            .OrderByDescending(x => x.Count)
            .Take(5)
            .ToListAsync(ct);

        var totalEvents = accessTotal + opTotal + authTotal + exceptionTotal + dataChangeTotal
            + fieldChangeTotal + permChangeTotal + policyTotal + outboundTotal + sysEventTotal;
        var totalAbnormal = access5xx + opDenied + opFailed + authFailed + exceptionTotal
            + policyDenied + outboundFailed + sysEventFailed;

        var healthLevel = exceptionTotal > 0 || access5xx > 0 || sysEventFailed > 0 || outboundFailed > 0
            ? "Critical"
            : (accessSlow > 0 || opDenied > 0 || authFailed > 0 || policyDenied > 0 ? "Warning" : "Healthy");

        return JsonSerializer.Serialize(new
        {
            LookbackHours = clampedHours,
            SlowRequestThresholdMs = clampedSlowMs,
            GeneratedAtUtc = utcNow,
            HealthLevel = healthLevel,
            TotalEvents = totalEvents,
            TotalAbnormal = totalAbnormal,
            Categories = new
            {
                Access = new { Total = accessTotal, Status5xx = access5xx, Status4xx = access4xx, SlowCount = accessSlow },
                Operations = new { Total = opTotal, Denied = opDenied, Failed = opFailed },
                Auth = new { Total = authTotal, Failed = authFailed },
                Exceptions = new { Total = exceptionTotal },
                DataChanges = new { Total = dataChangeTotal },
                FieldChanges = new { Total = fieldChangeTotal },
                PermissionChanges = new { Total = permChangeTotal },
                PolicyHits = new { Total = policyTotal, Denied = policyDenied },
                OutboundHttp = new { Total = outboundTotal, Failed = outboundFailed },
                SystemEvents = new { Total = sysEventTotal, Failed = sysEventFailed }
            },
            TopExceptions = topExceptions,
            TopSlowRoutes = topSlowRoutes,
            TopFailedAuthIps = topFailedAuthIps,
            TopFailedSystemEvents = topFailedSystemEvents
        }, CompactJson);
    }

    public async Task<string> SearchExceptionLogsAsync(
        IAgentUserContext user,
        string? exceptionType,
        string? source,
        string? severity,
        string? traceId,
        string? requestPath,
        int lookbackHours,
        int limit,
        CancellationToken ct)
    {
        if (!await HasLivePermissionAsync(user.UserId, LoggingModule.Read, ct))
        {
            return $"Access denied: missing required permission '{LoggingModule.Read}'.";
        }

        var clampedHours = Math.Clamp(lookbackHours, 1, 90 * 24);
        var clampedLimit = Math.Clamp(limit, 1, 20);
        var sinceUtc = clock.GetUtcNow().UtcDateTime.AddHours(-clampedHours);

        var query = db.ExceptionLogs.AsNoTracking()
            .Where(x => x.CreatedAtUtc >= sinceUtc);

        if (!string.IsNullOrWhiteSpace(exceptionType))
        {
            var et = exceptionType.Trim();
            query = query.Where(x => x.ExceptionType.Contains(et) || x.Message.Contains(et));
        }

        if (!string.IsNullOrWhiteSpace(source))
        {
            var src = source.Trim();
            query = query.Where(x => x.Source == src);
        }

        if (!string.IsNullOrWhiteSpace(severity))
        {
            var sev = severity.Trim();
            query = query.Where(x => x.Severity == sev);
        }

        if (!string.IsNullOrWhiteSpace(traceId))
        {
            var tid = traceId.Trim();
            query = query.Where(x => x.TraceId == tid);
        }

        if (!string.IsNullOrWhiteSpace(requestPath))
        {
            var rp = requestPath.Trim();
            query = query.Where(x => x.RequestPath != null && x.RequestPath.Contains(rp));
        }

        var rawRows = await query
            .OrderByDescending(x => x.CreatedAtUtc)
            .ThenByDescending(x => x.Id)
            .Take(clampedLimit)
            .Select(x => new
            {
                x.Id,
                x.TraceId,
                x.Source,
                x.Severity,
                x.ExceptionType,
                x.ErrorCode,
                x.StatusCode,
                x.Message,
                x.StackTrace,
                x.HttpMethod,
                x.RequestPath,
                x.ActorName,
                x.ClientIp,
                x.CreatedAtUtc
            })
            .ToListAsync(ct);

        var rows = rawRows.Select(x => new
        {
            x.Id,
            x.TraceId,
            x.Source,
            x.Severity,
            x.ExceptionType,
            x.ErrorCode,
            x.StatusCode,
            x.Message,
            StackTraceSnippet = (string?)(x.StackTrace is { Length: > 600 }
                ? string.Concat(x.StackTrace.AsSpan(0, 600), "...")
                : x.StackTrace),
            x.HttpMethod,
            x.RequestPath,
            x.ActorName,
            x.ClientIp,
            x.CreatedAtUtc
        }).ToList();

        return JsonSerializer.Serialize(new
        {
            LookbackHours = clampedHours,
            Count = rows.Count,
            Items = rows
        }, CompactJson);
    }

    public async Task<string> SearchAccessAndOutboundLogsAsync(
        IAgentUserContext user,
        string scope,
        string? pathOrHost,
        int? minStatusCode,
        long? minDurationMs,
        bool onlyErrors,
        string? traceId,
        int lookbackHours,
        int limit,
        CancellationToken ct)
    {
        if (!await HasLivePermissionAsync(user.UserId, LoggingModule.Read, ct))
        {
            return $"Access denied: missing required permission '{LoggingModule.Read}'.";
        }

        var clampedHours = Math.Clamp(lookbackHours, 1, 90 * 24);
        var clampedLimit = Math.Clamp(limit, 1, 20);
        var sinceUtc = clock.GetUtcNow().UtcDateTime.AddHours(-clampedHours);
        var normalizedScope = string.IsNullOrWhiteSpace(scope) ? "both" : scope.Trim().ToLowerInvariant();
        var includeAccess = normalizedScope is "both" or "access";
        var includeOutbound = normalizedScope is "both" or "outbound";

        object? accessItems = null;
        object? outboundItems = null;

        if (includeAccess)
        {
            var q = db.AccessLogs.AsNoTracking().Where(x => x.CreatedAtUtc >= sinceUtc);
            if (!string.IsNullOrWhiteSpace(pathOrHost))
            {
                var p = pathOrHost.Trim();
                q = q.Where(x => x.RequestPath.Contains(p));
            }
            if (minStatusCode.HasValue)
            {
                q = q.Where(x => x.StatusCode >= minStatusCode.Value);
            }
            if (onlyErrors)
            {
                q = q.Where(x => x.StatusCode >= 400);
            }
            if (minDurationMs.HasValue)
            {
                q = q.Where(x => x.DurationMs >= minDurationMs.Value);
            }
            if (!string.IsNullOrWhiteSpace(traceId))
            {
                var tid = traceId.Trim();
                q = q.Where(x => x.TraceId == tid);
            }

            accessItems = await q
                .OrderByDescending(x => x.CreatedAtUtc)
                .ThenByDescending(x => x.Id)
                .Take(clampedLimit)
                .Select(x => new
                {
                    x.Id,
                    x.TraceId,
                    x.HttpMethod,
                    x.RequestPath,
                    x.StatusCode,
                    x.DurationMs,
                    x.ActorName,
                    x.ClientIp,
                    x.IpLocation,
                    x.Browser,
                    x.DeviceType,
                    x.CreatedAtUtc
                })
                .ToListAsync(ct);
        }

        if (includeOutbound)
        {
            var q = db.OutboundHttpLogs.AsNoTracking().Where(x => x.CreatedAtUtc >= sinceUtc);
            if (!string.IsNullOrWhiteSpace(pathOrHost))
            {
                var h = pathOrHost.Trim();
                q = q.Where(x => x.TargetHost.Contains(h) || x.TargetUrl.Contains(h) || x.ClientName.Contains(h));
            }
            if (minStatusCode.HasValue)
            {
                q = q.Where(x => x.StatusCode != null && x.StatusCode >= minStatusCode.Value);
            }
            if (onlyErrors)
            {
                q = q.Where(x => !x.IsSuccess);
            }
            if (minDurationMs.HasValue)
            {
                q = q.Where(x => x.DurationMs >= minDurationMs.Value);
            }
            if (!string.IsNullOrWhiteSpace(traceId))
            {
                var tid = traceId.Trim();
                q = q.Where(x => x.TraceId == tid);
            }

            outboundItems = await q
                .OrderByDescending(x => x.CreatedAtUtc)
                .ThenByDescending(x => x.Id)
                .Take(clampedLimit)
                .Select(x => new
                {
                    x.Id,
                    x.TraceId,
                    x.ClientName,
                    x.HttpMethod,
                    x.TargetHost,
                    x.TargetUrl,
                    x.StatusCode,
                    x.IsSuccess,
                    x.DurationMs,
                    x.ErrorType,
                    x.ErrorMessage,
                    x.CreatedAtUtc
                })
                .ToListAsync(ct);
        }

        return JsonSerializer.Serialize(new
        {
            LookbackHours = clampedHours,
            Scope = normalizedScope,
            AccessLogs = accessItems,
            OutboundHttpLogs = outboundItems
        }, CompactJson);
    }

    public async Task<string> SearchSecurityAndAuthLogsAsync(
        IAgentUserContext user,
        string focus,
        string? clientIp,
        string? userName,
        bool onlyAbnormal,
        string? traceId,
        int lookbackHours,
        int limit,
        CancellationToken ct)
    {
        if (!await HasLivePermissionAsync(user.UserId, LoggingModule.Read, ct))
        {
            return $"Access denied: missing required permission '{LoggingModule.Read}'.";
        }

        var clampedHours = Math.Clamp(lookbackHours, 1, 90 * 24);
        var clampedLimit = Math.Clamp(limit, 1, 20);
        var sinceUtc = clock.GetUtcNow().UtcDateTime.AddHours(-clampedHours);
        var normalizedFocus = string.IsNullOrWhiteSpace(focus) ? "all" : focus.Trim().ToLowerInvariant();
        var includeAuth = normalizedFocus is "all" or "auth";
        var includePolicy = normalizedFocus is "all" or "policy";
        var includePerm = normalizedFocus is "all" or "permission";

        object? authItems = null;
        object? policyItems = null;
        object? permItems = null;

        if (includeAuth)
        {
            var q = db.AuthLogs.AsNoTracking().Where(x => x.CreatedAtUtc >= sinceUtc);
            if (onlyAbnormal) q = q.Where(x => !x.IsSuccess);
            if (!string.IsNullOrWhiteSpace(clientIp))
            {
                var ip = clientIp.Trim();
                q = q.Where(x => x.ClientIp == ip);
            }
            if (!string.IsNullOrWhiteSpace(userName))
            {
                var u = userName.Trim();
                q = q.Where(x => x.UserName.Contains(u));
            }
            if (!string.IsNullOrWhiteSpace(traceId))
            {
                var tid = traceId.Trim();
                q = q.Where(x => x.TraceId == tid);
            }

            authItems = await q
                .OrderByDescending(x => x.CreatedAtUtc)
                .ThenByDescending(x => x.Id)
                .Take(clampedLimit)
                .Select(x => new
                {
                    x.Id,
                    x.TraceId,
                    x.UserName,
                    x.EventType,
                    x.IsSuccess,
                    x.FailureCode,
                    x.Reason,
                    x.ClientIp,
                    x.IpLocation,
                    x.Browser,
                    x.OperatingSystem,
                    x.DeviceType,
                    x.CreatedAtUtc
                })
                .ToListAsync(ct);
        }

        if (includePolicy)
        {
            var q = db.PolicyHitLogs.AsNoTracking().Where(x => x.CreatedAtUtc >= sinceUtc);
            if (onlyAbnormal) q = q.Where(x => x.Decision == PolicyDecisions.Deny);
            if (!string.IsNullOrWhiteSpace(clientIp))
            {
                var ip = clientIp.Trim();
                q = q.Where(x => x.ClientIp == ip);
            }
            if (!string.IsNullOrWhiteSpace(userName))
            {
                var u = userName.Trim();
                q = q.Where(x => x.ActorName != null && x.ActorName.Contains(u));
            }
            if (!string.IsNullOrWhiteSpace(traceId))
            {
                var tid = traceId.Trim();
                q = q.Where(x => x.TraceId == tid);
            }

            policyItems = await q
                .OrderByDescending(x => x.CreatedAtUtc)
                .ThenByDescending(x => x.Id)
                .Take(clampedLimit)
                .Select(x => new
                {
                    x.Id,
                    x.TraceId,
                    x.PolicyType,
                    x.PolicyName,
                    x.Decision,
                    x.DenyReasonCode,
                    x.RequiredPermissions,
                    x.RequestPath,
                    x.ActorName,
                    x.ClientIp,
                    x.CreatedAtUtc
                })
                .ToListAsync(ct);
        }

        if (includePerm)
        {
            var q = db.PermissionChangeLogs.AsNoTracking().Where(x => x.CreatedAtUtc >= sinceUtc);
            if (!string.IsNullOrWhiteSpace(clientIp))
            {
                var ip = clientIp.Trim();
                q = q.Where(x => x.ClientIp == ip);
            }
            if (!string.IsNullOrWhiteSpace(userName))
            {
                var u = userName.Trim();
                q = q.Where(x => (x.ActorName != null && x.ActorName.Contains(u)) || (x.TargetName != null && x.TargetName.Contains(u)));
            }
            if (!string.IsNullOrWhiteSpace(traceId))
            {
                var tid = traceId.Trim();
                q = q.Where(x => x.TraceId == tid);
            }

            permItems = await q
                .OrderByDescending(x => x.CreatedAtUtc)
                .ThenByDescending(x => x.Id)
                .Take(clampedLimit)
                .Select(x => new
                {
                    x.Id,
                    x.TraceId,
                    x.ChangeCategory,
                    x.Operation,
                    x.TargetType,
                    x.TargetId,
                    x.TargetName,
                    x.ActorName,
                    x.ClientIp,
                    x.CreatedAtUtc
                })
                .ToListAsync(ct);
        }

        return JsonSerializer.Serialize(new
        {
            LookbackHours = clampedHours,
            Focus = normalizedFocus,
            AuthLogs = authItems,
            PolicyHitLogs = policyItems,
            PermissionChangeLogs = permItems
        }, CompactJson);
    }

    public async Task<string> SearchDataAndFieldChangesAsync(
        IAgentUserContext user,
        string? tableName,
        string? entityType,
        string? entityId,
        string? fieldName,
        string? operation,
        string? actorName,
        string? traceId,
        int lookbackHours,
        int limit,
        CancellationToken ct)
    {
        if (!await HasLivePermissionAsync(user.UserId, LoggingModule.Read, ct))
        {
            return $"Access denied: missing required permission '{LoggingModule.Read}'.";
        }

        var clampedHours = Math.Clamp(lookbackHours, 1, 90 * 24);
        var clampedLimit = Math.Clamp(limit, 1, 20);
        var sinceUtc = clock.GetUtcNow().UtcDateTime.AddHours(-clampedHours);

        var dataQuery = db.DataChangeLogs.AsNoTracking().Where(x => x.CreatedAtUtc >= sinceUtc);
        var fieldQuery = db.FieldChangeLogs.AsNoTracking().Where(x => x.CreatedAtUtc >= sinceUtc);

        if (!string.IsNullOrWhiteSpace(tableName))
        {
            var tn = tableName.Trim();
            dataQuery = dataQuery.Where(x => x.TableName.Contains(tn));
            fieldQuery = fieldQuery.Where(x => x.TableName.Contains(tn));
        }

        if (!string.IsNullOrWhiteSpace(entityType))
        {
            var et = entityType.Trim();
            dataQuery = dataQuery.Where(x => x.EntityType.Contains(et));
            fieldQuery = fieldQuery.Where(x => x.EntityType.Contains(et));
        }

        if (!string.IsNullOrWhiteSpace(entityId))
        {
            var eid = entityId.Trim();
            dataQuery = dataQuery.Where(x => x.EntityId == eid);
            fieldQuery = fieldQuery.Where(x => x.EntityId == eid);
        }

        if (!string.IsNullOrWhiteSpace(operation))
        {
            var op = operation.Trim();
            dataQuery = dataQuery.Where(x => x.Operation == op);
            fieldQuery = fieldQuery.Where(x => x.Operation == op);
        }

        if (!string.IsNullOrWhiteSpace(actorName))
        {
            var an = actorName.Trim();
            dataQuery = dataQuery.Where(x => x.ActorName != null && x.ActorName.Contains(an));
            fieldQuery = fieldQuery.Where(x => x.ActorName != null && x.ActorName.Contains(an));
        }

        if (!string.IsNullOrWhiteSpace(traceId))
        {
            var tid = traceId.Trim();
            dataQuery = dataQuery.Where(x => x.TraceId == tid);
            fieldQuery = fieldQuery.Where(x => x.TraceId == tid);
        }

        if (!string.IsNullOrWhiteSpace(fieldName))
        {
            var fn = fieldName.Trim();
            fieldQuery = fieldQuery.Where(x => x.FieldName.Contains(fn));
        }

        var dataChanges = await dataQuery
            .OrderByDescending(x => x.CreatedAtUtc)
            .ThenByDescending(x => x.Id)
            .Take(clampedLimit)
            .Select(x => new
            {
                x.Id,
                x.TraceId,
                x.EntityType,
                x.TableName,
                x.EntityId,
                x.Operation,
                x.ChangedFieldCount,
                x.ActorName,
                x.CreatedAtUtc
            })
            .ToListAsync(ct);

        var fieldChanges = await fieldQuery
            .OrderByDescending(x => x.CreatedAtUtc)
            .ThenByDescending(x => x.Id)
            .Take(clampedLimit)
            .Select(x => new
            {
                x.Id,
                x.TraceId,
                x.EntityType,
                x.TableName,
                x.EntityId,
                x.Operation,
                x.FieldName,
                x.BeforeValue,
                x.AfterValue,
                x.ActorName,
                x.CreatedAtUtc
            })
            .ToListAsync(ct);

        return JsonSerializer.Serialize(new
        {
            LookbackHours = clampedHours,
            DataChanges = dataChanges,
            FieldChanges = fieldChanges
        }, CompactJson);
    }

    public async Task<string> SearchSystemEventLogsAsync(
        IAgentUserContext user,
        string? eventCategory,
        string? direction,
        string? status,
        string? eventName,
        string? traceId,
        int lookbackHours,
        int limit,
        CancellationToken ct)
    {
        if (!await HasLivePermissionAsync(user.UserId, LoggingModule.Read, ct))
        {
            return $"Access denied: missing required permission '{LoggingModule.Read}'.";
        }

        var clampedHours = Math.Clamp(lookbackHours, 1, 90 * 24);
        var clampedLimit = Math.Clamp(limit, 1, 20);
        var sinceUtc = clock.GetUtcNow().UtcDateTime.AddHours(-clampedHours);

        var query = db.SystemEventLogs.AsNoTracking()
            .Where(x => x.CreatedAtUtc >= sinceUtc);

        if (!string.IsNullOrWhiteSpace(eventCategory))
        {
            var cat = eventCategory.Trim();
            query = query.Where(x => x.EventCategory == cat);
        }

        if (!string.IsNullOrWhiteSpace(direction))
        {
            var dir = direction.Trim();
            query = query.Where(x => x.Direction == dir);
        }

        if (!string.IsNullOrWhiteSpace(status))
        {
            var st = status.Trim();
            query = query.Where(x => x.Status == st);
        }

        if (!string.IsNullOrWhiteSpace(eventName))
        {
            var en = eventName.Trim();
            query = query.Where(x => x.EventName.Contains(en) || (x.Target != null && x.Target.Contains(en)));
        }

        if (!string.IsNullOrWhiteSpace(traceId))
        {
            var tid = traceId.Trim();
            query = query.Where(x => x.TraceId == tid);
        }

        var rows = await query
            .OrderByDescending(x => x.CreatedAtUtc)
            .ThenByDescending(x => x.Id)
            .Take(clampedLimit)
            .Select(x => new
            {
                x.Id,
                x.TraceId,
                x.EventCategory,
                x.EventName,
                x.Direction,
                x.Status,
                x.DurationMs,
                x.Target,
                x.Summary,
                x.ErrorCode,
                x.ErrorMessage,
                x.ActorName,
                x.CreatedAtUtc
            })
            .ToListAsync(ct);

        return JsonSerializer.Serialize(new
        {
            LookbackHours = clampedHours,
            Count = rows.Count,
            Items = rows
        }, CompactJson);
    }

    public async Task<string> CorrelateLogsMultiDimAsync(
        IAgentUserContext user,
        string? traceId,
        string? userId,
        string? sessionId,
        string? clientIp,
        int lookbackHours,
        int limit,
        CancellationToken ct)
    {
        if (!await HasLivePermissionAsync(user.UserId, LoggingModule.Read, ct))
        {
            return $"Access denied: missing required permission '{LoggingModule.Read}'.";
        }

        Guid? parsedUserId = null;
        if (!string.IsNullOrWhiteSpace(userId))
        {
            if (!Guid.TryParse(userId.Trim(), out var uid))
            {
                return "Invalid argument: userId must be a valid GUID.";
            }
            parsedUserId = uid;
        }

        Guid? parsedSessionId = null;
        if (!string.IsNullOrWhiteSpace(sessionId))
        {
            if (!Guid.TryParse(sessionId.Trim(), out var sid))
            {
                return "Invalid argument: sessionId must be a valid GUID.";
            }
            parsedSessionId = sid;
        }

        var clampedHours = Math.Clamp(lookbackHours, 1, 31 * 24);
        var clampedLimit = Math.Clamp(limit, 1, 60);
        var utcNow = clock.GetUtcNow().UtcDateTime;

        try
        {
            var result = await correlationService.CorrelateAsync(
                user.UserId,
                new LogCorrelationRequest(
                    TraceId: string.IsNullOrWhiteSpace(traceId) ? null : traceId.Trim(),
                    UserId: parsedUserId,
                    SessionId: parsedSessionId,
                    ClientIp: string.IsNullOrWhiteSpace(clientIp) ? null : clientIp.Trim(),
                    FromUtc: utcNow.AddHours(-clampedHours),
                    ToUtc: utcNow,
                    Limit: clampedLimit),
                ct);

            return JsonSerializer.Serialize(new
            {
                result.Summary,
                Timeline = result.Timeline.Take(clampedLimit).Select(item => new
                {
                    item.Category,
                    item.TimestampUtc,
                    item.TraceId,
                    item.Title,
                    item.Summary,
                    item.Status,
                    item.Severity,
                    item.DurationMs,
                    item.ActorName,
                    item.ClientIp,
                    item.IpLocation
                }),
                FlowNodeCount = result.FlowGraph.Nodes.Count,
                FlowEdgeCount = result.FlowGraph.Edges.Count
            }, CompactJson);
        }
        catch (ApiException ex)
        {
            return $"Tool error ({ex.Code}): {ex.Title}";
        }
    }

    public async Task<string> SearchAuditEventsAsync(
        IAgentUserContext user,
        string? action,
        string? traceId,
        string? outcome,
        int lookbackHours,
        int limit,
        CancellationToken ct)
    {
        if (!await HasLivePermissionAsync(user.UserId, LoggingModule.Read, ct))
        {
            return $"Access denied: missing required permission '{LoggingModule.Read}'.";
        }

        var clampedHours = Math.Clamp(lookbackHours, 1, 90 * 24);
        var clampedLimit = Math.Clamp(limit, 1, 20);
        var sinceUtc = clock.GetUtcNow().UtcDateTime.AddHours(-clampedHours);

        var query = db.OperationLogs.AsNoTracking()
            .Where(a => a.CreatedAtUtc >= sinceUtc);

        if (!string.IsNullOrWhiteSpace(action))
        {
            var act = action.Trim();
            query = query.Where(a => a.Action.Contains(act) || a.LocalizedTitle.Contains(act));
        }

        if (!string.IsNullOrWhiteSpace(traceId))
        {
            var tid = traceId.Trim();
            query = query.Where(a => a.TraceId == tid);
        }

        if (!string.IsNullOrWhiteSpace(outcome))
        {
            var oc = outcome.Trim();
            if (string.Equals(oc, "Failed", StringComparison.OrdinalIgnoreCase))
            {
                oc = OperationOutcomes.Failure;
            }
            query = query.Where(a => a.Outcome == oc);
        }

        var rows = await query
            .OrderByDescending(a => a.CreatedAtUtc)
            .ThenByDescending(a => a.Id)
            .Take(clampedLimit)
            .Select(a => new
            {
                a.Id,
                a.ActorName,
                a.Action,
                a.LocalizedTitle,
                a.ModuleKey,
                a.ResourceType,
                a.ResourceId,
                a.Outcome,
                a.FailureCode,
                a.ClientIp,
                a.IpLocation,
                a.TraceId,
                a.RequestSummary,
                a.CreatedAtUtc
            })
            .ToListAsync(ct);

        return JsonSerializer.Serialize(new
        {
            LookbackHours = clampedHours,
            Count = rows.Count,
            Items = rows
        }, CompactJson);
    }

    public async Task<string> LookupAuditTraceAsync(
        IAgentUserContext user,
        string refType,
        string refId,
        CancellationToken ct)
    {
        if (!await HasLivePermissionAsync(user.UserId, LoggingModule.Read, ct))
        {
            return $"Access denied: missing required permission '{LoggingModule.Read}'.";
        }

        var normalizedRefId = refId?.Trim();
        if (string.IsNullOrWhiteSpace(normalizedRefId))
        {
            return "Invalid argument: refId is required.";
        }

        try
        {
            string? traceId = null;
            if (string.Equals(refType?.Trim(), "TraceId", StringComparison.OrdinalIgnoreCase))
            {
                traceId = normalizedRefId;
            }
            else if (Guid.TryParse(normalizedRefId, out var parsedGuid))
            {
                traceId = await db.OperationLogs.AsNoTracking()
                    .Where(x => x.Id == parsedGuid || x.ResourceId == normalizedRefId)
                    .OrderByDescending(x => x.CreatedAtUtc)
                    .Select(x => x.TraceId)
                    .FirstOrDefaultAsync(ct)
                    ?? await db.ExceptionLogs.AsNoTracking()
                        .Where(x => x.Id == parsedGuid)
                        .Select(x => x.TraceId)
                        .FirstOrDefaultAsync(ct)
                    ?? await db.SystemEventLogs.AsNoTracking()
                        .Where(x => x.Id == parsedGuid)
                        .Select(x => x.TraceId)
                        .FirstOrDefaultAsync(ct)
                    ?? await db.Jobs.AsNoTracking()
                        .Where(j => j.Id == parsedGuid)
                        .Select(j => j.CorrelationId)
                        .FirstOrDefaultAsync(ct);
            }
            else
            {
                traceId = await db.OperationLogs.AsNoTracking()
                    .Where(x => x.ResourceId == normalizedRefId)
                    .OrderByDescending(x => x.CreatedAtUtc)
                    .Select(x => x.TraceId)
                    .FirstOrDefaultAsync(ct) ?? normalizedRefId;
            }

            if (string.IsNullOrWhiteSpace(traceId))
            {
                return $"Tool error (TRACE_NOT_FOUND): 未找到与 {refType}:{normalizedRefId} 关联的追踪链路。";
            }

            var detail = await correlationService.CorrelateAsync(
                user.UserId,
                new LogCorrelationRequest(TraceId: traceId, Limit: 50),
                ct);
            return JsonSerializer.Serialize(detail, CompactJson);
        }
        catch (ApiException ex)
        {
            return $"Tool error ({ex.Code}): {ex.Title}";
        }
    }

    public async Task<IReadOnlyList<AgentOpsLogSummaryItem>> QueryRecentOperationLogsAsync(
        DateTime sinceUtc,
        string? traceId,
        string? actionSubstring,
        bool onlyAbnormal,
        int limit,
        CancellationToken ct)
    {
        var clampedLimit = Math.Clamp(limit <= 0 ? 10 : limit, 1, 20);
        var query = db.OperationLogs.AsNoTracking()
            .Where(a => a.CreatedAtUtc >= sinceUtc);

        if (onlyAbnormal)
        {
            query = query.Where(a => a.Outcome != OperationOutcomes.Success);
        }

        if (!string.IsNullOrWhiteSpace(traceId))
        {
            var tid = traceId.Trim();
            query = query.Where(a => a.TraceId == tid);
        }

        if (!string.IsNullOrWhiteSpace(actionSubstring))
        {
            var act = actionSubstring.Trim();
            query = query.Where(a => a.Action.Contains(act) || a.LocalizedTitle.Contains(act));
        }

        return await query
            .OrderByDescending(a => a.CreatedAtUtc)
            .ThenByDescending(a => a.Id)
            .Take(clampedLimit)
            .Select(a => new AgentOpsLogSummaryItem(
                a.Action,
                a.ResourceType,
                a.ResourceId,
                a.Outcome,
                a.TraceId,
                a.CreatedAtUtc))
            .ToListAsync(ct);
    }

    private async Task<bool> HasLivePermissionAsync(Guid userId, string permissionCode, CancellationToken ct)
    {
        var userContext = await authScope.GetCurrentUserContextAsync(userId, ct);
        return userContext.PermissionCodes.Contains(permissionCode, StringComparer.Ordinal);
    }
}

public sealed class LoggingAgentToolProvider(LoggingAgentTools tools) : IAgentToolCatalogProvider
{
    public const string ModuleKey = "logging";
    public const string AnalystAgentSlug = "log-analyst";

    internal static readonly IReadOnlyList<ModuleAgentToolSpec> DeclaredSpecs =
    [
        new("get_log_health_summary", "logging", LoggingModule.Read, false, "汇总全部 10 类分区日志的健康快照、异常 Top 聚类、慢请求路由、登录失败 IP/归属地与后台系统事件失败统计。"),
        new("search_exception_logs", "logging", LoggingModule.Read, false, "按异常类型、来源（Http/Hangfire/Cap/Logger）、级别、路径或 TraceId 检索异常日志与脱敏堆栈摘要。"),
        new("search_access_and_outbound_logs", "logging", LoggingModule.Read, false, "检索入站访问日志（慢请求/5xx/4xx/归属地/设备）与出站 HTTP 外部调用日志（失败/超时/目标主机）。"),
        new("search_security_and_auth_logs", "logging", LoggingModule.Read, false, "联动检索登录认证日志（含离线 IP 归属地）、安全策略命中拒绝日志与高危权限变更日志。"),
        new("search_data_and_field_changes", "logging", LoggingModule.Read, false, "按表名、实体、字段名、操作类型或操作人回溯数据变更与字段级前后差异历史。"),
        new("search_system_event_logs", "logging", LoggingModule.Read, false, "检索 Hangfire 后台任务、定时任务、CAP 集成事件发布/消费与 SignalR 实时推送日志。"),
        new("correlate_logs_multidim", "logging", LoggingModule.Read, false, "按 TraceId、UserId、SessionId 或 ClientIp 跨全部 10 张日志分区表聚合统一时间线与异常计数。"),
        new("search_audit_events", "logging", LoggingModule.Read, false, "按动作关键字、TraceId、结果与回溯时间（最长 90 天）检索近期脱敏操作与审计日志（最多 20 条）。"),
        new("lookup_audit_trace", "logging", LoggingModule.Read, false, "按关联类型（TraceId/OperationLog/ExceptionLog/SystemEventLog/BackgroundJob）查询跨模块全链路追踪与关联日志。")
    ];

    private static readonly IReadOnlyList<AgentToolCatalogItem> CatalogItems = DeclaredSpecs
        .Select(s => new AgentToolCatalogItem(s.Name, s.Description ?? s.Name, s.RequiredPermission, s.IsWriteOperation, s.Category, ModuleKey))
        .ToList();

    public string OwnerModuleKey => ModuleKey;

    public IReadOnlyList<AgentToolCatalogItem> DescribeTools() => CatalogItems;

    public IReadOnlyList<AgentToolDescriptor> CreateTools(
        IAgentUserContext userContext,
        IReadOnlySet<string>? allowedToolNames,
        bool requireApprovalForWriteTools)
    {
        bool IsAllowed(string name) => allowedToolNames is null || allowedToolNames.Contains(name);
        var list = new List<AgentToolDescriptor>();

        if (!userContext.HasPermission(LoggingModule.Read))
        {
            return list;
        }

        if (IsAllowed("get_log_health_summary"))
        {
            list.Add(new AgentToolDescriptor(
                AIFunctionFactory.Create(
                    (
                        [Description("Hours to look back (1 to 168, default 24).")] int lookbackHours = 24,
                        [Description("Slow HTTP request threshold in ms (100 to 60000, default 1000).")] long slowRequestThresholdMs = 1000,
                        CancellationToken ct = default) =>
                        tools.GetLogHealthSummaryAsync(
                            userContext,
                            lookbackHours <= 0 ? 24 : lookbackHours,
                            slowRequestThresholdMs <= 0 ? 1000 : slowRequestThresholdMs,
                            ct),
                    name: "get_log_health_summary",
                    description: "Returns a cross-category health snapshot across all 10 partitioned log tables including top exceptions, slow routes, failed auth IPs, and failed background/messaging events."),
                new AgentToolMetadata("get_log_health_summary", DeclaredSpecs[0].Description!, LoggingModule.Read, false, "logging")));
        }

        if (IsAllowed("search_exception_logs"))
        {
            list.Add(new AgentToolDescriptor(
                AIFunctionFactory.Create(
                    (
                        [Description("Optional substring filter on exception type or message.")] string? exceptionType = null,
                        [Description("Optional source filter: Http, Hangfire, Cap, Logger, or Background.")] string? source = null,
                        [Description("Optional severity filter: Error, Warning, Critical.")] string? severity = null,
                        [Description("Optional exact TraceId.")] string? traceId = null,
                        [Description("Optional substring filter on request path.")] string? requestPath = null,
                        [Description("Hours to look back (1 to 2160, default 24).")] int lookbackHours = 24,
                        [Description("Max rows to return (1 to 20, default 15).")] int limit = 15,
                        CancellationToken ct = default) =>
                        tools.SearchExceptionLogsAsync(
                            userContext,
                            exceptionType,
                            source,
                            severity,
                            traceId,
                            requestPath,
                            lookbackHours <= 0 ? 24 : lookbackHours,
                            limit <= 0 ? 15 : limit,
                            ct),
                    name: "search_exception_logs",
                    description: "Searches exception logs with stack trace snippets, HTTP paths, sources, and TraceIds."),
                new AgentToolMetadata("search_exception_logs", DeclaredSpecs[1].Description!, LoggingModule.Read, false, "logging")));
        }

        if (IsAllowed("search_access_and_outbound_logs"))
        {
            list.Add(new AgentToolDescriptor(
                AIFunctionFactory.Create(
                    (
                        [Description("Query scope: both, access, or outbound (default both).")] string scope = "both",
                        [Description("Optional substring filter on request path, target host, URL, or HTTP client name.")] string? pathOrHost = null,
                        [Description("Optional minimum HTTP status code (e.g. 400 or 500).")] int? minStatusCode = null,
                        [Description("Optional minimum latency in milliseconds (e.g. 1000 for slow calls).")] long? minDurationMs = null,
                        [Description("When true, returns only failed or >=400 requests.")] bool onlyErrors = false,
                        [Description("Optional exact TraceId.")] string? traceId = null,
                        [Description("Hours to look back (1 to 2160, default 24).")] int lookbackHours = 24,
                        [Description("Max rows per category (1 to 20, default 15).")] int limit = 15,
                        CancellationToken ct = default) =>
                        tools.SearchAccessAndOutboundLogsAsync(
                            userContext,
                            scope,
                            pathOrHost,
                            minStatusCode,
                            minDurationMs,
                            onlyErrors,
                            traceId,
                            lookbackHours <= 0 ? 24 : lookbackHours,
                            limit <= 0 ? 15 : limit,
                            ct),
                    name: "search_access_and_outbound_logs",
                    description: "Searches inbound HTTP access logs (latency, status codes, GeoIP, device) and outbound HTTP dependency logs."),
                new AgentToolMetadata("search_access_and_outbound_logs", DeclaredSpecs[2].Description!, LoggingModule.Read, false, "logging")));
        }

        if (IsAllowed("search_security_and_auth_logs"))
        {
            list.Add(new AgentToolDescriptor(
                AIFunctionFactory.Create(
                    (
                        [Description("Focus area: all, auth, policy, or permission (default all).")] string focus = "all",
                        [Description("Optional exact client IP address.")] string? clientIp = null,
                        [Description("Optional substring filter on username, actor name, or target name.")] string? userName = null,
                        [Description("When true, filters auth logs to failures and policy hits to denials (default true).")] bool onlyAbnormal = true,
                        [Description("Optional exact TraceId.")] string? traceId = null,
                        [Description("Hours to look back (1 to 2160, default 24).")] int lookbackHours = 24,
                        [Description("Max rows per category (1 to 20, default 15).")] int limit = 15,
                        CancellationToken ct = default) =>
                        tools.SearchSecurityAndAuthLogsAsync(
                            userContext,
                            focus,
                            clientIp,
                            userName,
                            onlyAbnormal,
                            traceId,
                            lookbackHours <= 0 ? 24 : lookbackHours,
                            limit <= 0 ? 15 : limit,
                            ct),
                    name: "search_security_and_auth_logs",
                    description: "Searches authentication logs (with offline IP geolocation), security policy denials (CSRF/IP allowlist/permissions), and permission changes."),
                new AgentToolMetadata("search_security_and_auth_logs", DeclaredSpecs[3].Description!, LoggingModule.Read, false, "logging")));
        }

        if (IsAllowed("search_data_and_field_changes"))
        {
            list.Add(new AgentToolDescriptor(
                AIFunctionFactory.Create(
                    (
                        [Description("Optional database table name substring (e.g. users, roles, system_settings).")] string? tableName = null,
                        [Description("Optional entity type substring (e.g. ApplicationUser, ApplicationRole).")] string? entityType = null,
                        [Description("Optional exact entity primary key string.")] string? entityId = null,
                        [Description("Optional field/property name substring (e.g. DisplayName, IsActive).")] string? fieldName = null,
                        [Description("Optional operation filter: Insert, Update, Delete, SoftDelete, Restore.")] string? operation = null,
                        [Description("Optional actor name substring.")] string? actorName = null,
                        [Description("Optional exact TraceId.")] string? traceId = null,
                        [Description("Hours to look back (1 to 2160, default 24).")] int lookbackHours = 24,
                        [Description("Max rows per category (1 to 20, default 15).")] int limit = 15,
                        CancellationToken ct = default) =>
                        tools.SearchDataAndFieldChangesAsync(
                            userContext,
                            tableName,
                            entityType,
                            entityId,
                            fieldName,
                            operation,
                            actorName,
                            traceId,
                            lookbackHours <= 0 ? 24 : lookbackHours,
                            limit <= 0 ? 15 : limit,
                            ct),
                    name: "search_data_and_field_changes",
                    description: "Searches entity data change logs and field-level Before/After diff history across the database."),
                new AgentToolMetadata("search_data_and_field_changes", DeclaredSpecs[4].Description!, LoggingModule.Read, false, "logging")));
        }

        if (IsAllowed("search_system_event_logs"))
        {
            list.Add(new AgentToolDescriptor(
                AIFunctionFactory.Create(
                    (
                        [Description("Optional category: BackgroundJob, RecurringTask, IntegrationEvent, or RealtimePush.")] string? eventCategory = null,
                        [Description("Optional direction: Executed, Published, Consumed, or Sent.")] string? direction = null,
                        [Description("Optional status: Succeeded or Failed.")] string? status = null,
                        [Description("Optional substring filter on event/job name or target.")] string? eventName = null,
                        [Description("Optional exact TraceId.")] string? traceId = null,
                        [Description("Hours to look back (1 to 2160, default 24).")] int lookbackHours = 24,
                        [Description("Max rows to return (1 to 20, default 15).")] int limit = 15,
                        CancellationToken ct = default) =>
                        tools.SearchSystemEventLogsAsync(
                            userContext,
                            eventCategory,
                            direction,
                            status,
                            eventName,
                            traceId,
                            lookbackHours <= 0 ? 24 : lookbackHours,
                            limit <= 0 ? 15 : limit,
                            ct),
                    name: "search_system_event_logs",
                    description: "Searches Hangfire background jobs, recurring tasks, CAP integration events (published/consumed), and SignalR realtime push logs."),
                new AgentToolMetadata("search_system_event_logs", DeclaredSpecs[5].Description!, LoggingModule.Read, false, "logging")));
        }

        if (IsAllowed("correlate_logs_multidim"))
        {
            list.Add(new AgentToolDescriptor(
                AIFunctionFactory.Create(
                    (
                        [Description("Optional W3C TraceId to correlate across all 10 log tables.")] string? traceId = null,
                        [Description("Optional User GUID to correlate all activities for a user.")] string? userId = null,
                        [Description("Optional Session GUID to correlate a single login session.")] string? sessionId = null,
                        [Description("Optional client IP address to correlate all activity from an IP.")] string? clientIp = null,
                        [Description("Hours to look back (1 to 744, default 24).")] int lookbackHours = 24,
                        [Description("Max timeline items to return (1 to 60, default 40).")] int limit = 40,
                        CancellationToken ct = default) =>
                        tools.CorrelateLogsMultiDimAsync(
                            userContext,
                            traceId,
                            userId,
                            sessionId,
                            clientIp,
                            lookbackHours <= 0 ? 24 : lookbackHours,
                            limit <= 0 ? 40 : limit,
                            ct),
                    name: "correlate_logs_multidim",
                    description: "Correlates all 10 log categories by TraceId, UserId, SessionId, or ClientIp into a unified summary and chronological timeline."),
                new AgentToolMetadata("correlate_logs_multidim", DeclaredSpecs[6].Description!, LoggingModule.Read, false, "logging")));
        }

        if (IsAllowed("search_audit_events"))
        {
            list.Add(new AgentToolDescriptor(
                AIFunctionFactory.Create(
                    (
                        [Description("Optional substring filter for operation/audit action or title (e.g. Users.Create, Roles, cache).")] string? action = null,
                        [Description("Optional exact W3C TraceId to correlate events.")] string? traceId = null,
                        [Description("Optional outcome filter: Success, Denied, or Failure.")] string? outcome = null,
                        [Description("Hours to look back (1 to 2160, default 24).")] int lookbackHours = 24,
                        [Description("Max events to return (1 to 20, default 15).")] int limit = 15,
                        CancellationToken ct = default) =>
                        tools.SearchAuditEventsAsync(
                            userContext,
                            action,
                            traceId,
                            outcome,
                            lookbackHours <= 0 ? 24 : lookbackHours,
                            limit <= 0 ? 15 : limit,
                            ct),
                    name: "search_audit_events",
                    description: "Searches recent operation and audit logs (max 90 days, max 20 rows) filtered by action, traceId, or outcome."),
                new AgentToolMetadata("search_audit_events", DeclaredSpecs[7].Description!, LoggingModule.Read, false, "logging")));
        }

        if (IsAllowed("lookup_audit_trace"))
        {
            list.Add(new AgentToolDescriptor(
                AIFunctionFactory.Create(
                    (
                        [Description("Reference type, e.g. TraceId, OperationLog, ExceptionLog, SystemEventLog, AuditEvent, or BackgroundJob.")] string refType,
                        [Description("Reference ID (TraceId string or resource GUID).")] string refId,
                        CancellationToken ct) =>
                        tools.LookupAuditTraceAsync(userContext, refType, refId, ct),
                    name: "lookup_audit_trace",
                    description: "Looks up cross-module correlated log trace and execution history by reference type and ID."),
                new AgentToolMetadata("lookup_audit_trace", DeclaredSpecs[8].Description!, LoggingModule.Read, false, "logging")));
        }

        return list;
    }
}

public sealed class LoggingAgentContextEnricher(
    AppDbContext db,
    IAuthorizationScopeService authScope) : IAgentContextEnricher
{
    public string ModuleKey => LoggingAgentToolProvider.ModuleKey;

    public bool CanHandle(string? entityType) =>
        string.Equals(entityType, "OperationLog", StringComparison.OrdinalIgnoreCase)
        || string.Equals(entityType, "AuditEvent", StringComparison.OrdinalIgnoreCase)
        || string.Equals(entityType, "ExceptionLog", StringComparison.OrdinalIgnoreCase)
        || string.Equals(entityType, "SystemEventLog", StringComparison.OrdinalIgnoreCase)
        || string.Equals(entityType, "TraceId", StringComparison.OrdinalIgnoreCase)
        || string.Equals(entityType, "ClientIp", StringComparison.OrdinalIgnoreCase);

    public async Task<AgentContextSnippet?> EnrichAsync(
        AgentPageContext pageContext,
        IAgentUserContext userContext,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(pageContext.EntityId))
        {
            return null;
        }

        var liveUser = await authScope.GetCurrentUserContextAsync(userContext.UserId, ct);
        if (!liveUser.PermissionCodes.Contains(LoggingModule.Read, StringComparer.Ordinal))
        {
            return null;
        }

        var entityType = pageContext.EntityType?.Trim();
        var rawId = pageContext.EntityId.Trim();

        if ((string.Equals(entityType, "OperationLog", StringComparison.OrdinalIgnoreCase)
                || string.Equals(entityType, "AuditEvent", StringComparison.OrdinalIgnoreCase))
            && Guid.TryParse(rawId, out var eventId))
        {
            var evt = await db.OperationLogs.AsNoTracking()
                .Where(a => a.Id == eventId)
                .Select(a => new
                {
                    a.Id,
                    a.ActorName,
                    a.Action,
                    a.LocalizedTitle,
                    a.ResourceType,
                    a.ResourceId,
                    a.Outcome,
                    a.FailureCode,
                    a.ClientIp,
                    a.IpLocation,
                    a.TraceId,
                    a.CreatedAtUtc
                })
                .FirstOrDefaultAsync(ct);

            if (evt is null) return null;

            var sb = new StringBuilder();
            sb.AppendLine(CultureInfo.InvariantCulture, $"- OperationLogId: `{evt.Id:D}`");
            sb.AppendLine(CultureInfo.InvariantCulture, $"- Action / Outcome: `{evt.Action}` ({evt.LocalizedTitle}) / {evt.Outcome}");
            if (!string.IsNullOrWhiteSpace(evt.FailureCode))
                sb.AppendLine(CultureInfo.InvariantCulture, $"- FailureCode: `{evt.FailureCode}`");
            sb.AppendLine(CultureInfo.InvariantCulture, $"- Actor: {evt.ActorName} ({evt.ClientIp} {evt.IpLocation})");
            sb.AppendLine(CultureInfo.InvariantCulture, $"- Resource: {evt.ResourceType} ({evt.ResourceId})");
            sb.AppendLine(CultureInfo.InvariantCulture, $"- TraceId: `{evt.TraceId}`");
            sb.AppendLine(CultureInfo.InvariantCulture, $"- CreatedAtUtc: {evt.CreatedAtUtc:O}");

            return new AgentContextSnippet(
                ModuleKey: ModuleKey,
                EntityType: "OperationLog",
                Title: $"操作日志 {evt.LocalizedTitle} ({evt.Outcome})",
                SummaryMarkdown: sb.ToString().TrimEnd());
        }

        if (string.Equals(entityType, "ExceptionLog", StringComparison.OrdinalIgnoreCase)
            && Guid.TryParse(rawId, out var exId))
        {
            var ex = await db.ExceptionLogs.AsNoTracking()
                .Where(x => x.Id == exId)
                .Select(x => new
                {
                    x.Id,
                    x.TraceId,
                    x.Source,
                    x.Severity,
                    x.ExceptionType,
                    x.ErrorCode,
                    x.StatusCode,
                    x.Message,
                    x.HttpMethod,
                    x.RequestPath,
                    x.ActorName,
                    x.ClientIp,
                    x.CreatedAtUtc
                })
                .FirstOrDefaultAsync(ct);

            if (ex is null) return null;

            var sb = new StringBuilder();
            sb.AppendLine(CultureInfo.InvariantCulture, $"- ExceptionLogId: `{ex.Id:D}`");
            sb.AppendLine(CultureInfo.InvariantCulture, $"- Type / Source / Severity: `{ex.ExceptionType}` / {ex.Source} / {ex.Severity}");
            sb.AppendLine(CultureInfo.InvariantCulture, $"- Message: {ex.Message}");
            if (!string.IsNullOrWhiteSpace(ex.RequestPath))
                sb.AppendLine(CultureInfo.InvariantCulture, $"- Endpoint: `{ex.HttpMethod} {ex.RequestPath}` (HTTP {ex.StatusCode})");
            sb.AppendLine(CultureInfo.InvariantCulture, $"- TraceId: `{ex.TraceId}`");
            sb.AppendLine(CultureInfo.InvariantCulture, $"- CreatedAtUtc: {ex.CreatedAtUtc:O}");

            return new AgentContextSnippet(
                ModuleKey: ModuleKey,
                EntityType: "ExceptionLog",
                Title: $"异常日志 {ex.ExceptionType}",
                SummaryMarkdown: sb.ToString().TrimEnd());
        }

        if (string.Equals(entityType, "SystemEventLog", StringComparison.OrdinalIgnoreCase)
            && Guid.TryParse(rawId, out var sysEventId))
        {
            var se = await db.SystemEventLogs.AsNoTracking()
                .Where(x => x.Id == sysEventId)
                .Select(x => new
                {
                    x.Id,
                    x.TraceId,
                    x.EventCategory,
                    x.EventName,
                    x.Direction,
                    x.Status,
                    x.DurationMs,
                    x.Target,
                    x.Summary,
                    x.ErrorCode,
                    x.ErrorMessage,
                    x.CreatedAtUtc
                })
                .FirstOrDefaultAsync(ct);

            if (se is null) return null;

            var sb = new StringBuilder();
            sb.AppendLine(CultureInfo.InvariantCulture, $"- SystemEventLogId: `{se.Id:D}`");
            sb.AppendLine(CultureInfo.InvariantCulture, $"- Category / Direction / Status: {se.EventCategory} / {se.Direction} / {se.Status}");
            sb.AppendLine(CultureInfo.InvariantCulture, $"- EventName: `{se.EventName}` (Target: {se.Target ?? "-"})");
            if (se.DurationMs.HasValue)
                sb.AppendLine(CultureInfo.InvariantCulture, $"- DurationMs: {se.DurationMs.Value} ms");
            if (!string.IsNullOrWhiteSpace(se.ErrorMessage))
                sb.AppendLine(CultureInfo.InvariantCulture, $"- Error: `{se.ErrorCode}` {se.ErrorMessage}");
            sb.AppendLine(CultureInfo.InvariantCulture, $"- TraceId: `{se.TraceId}`");
            sb.AppendLine(CultureInfo.InvariantCulture, $"- CreatedAtUtc: {se.CreatedAtUtc:O}");

            return new AgentContextSnippet(
                ModuleKey: ModuleKey,
                EntityType: "SystemEventLog",
                Title: $"系统事件 {se.EventName} ({se.Status})",
                SummaryMarkdown: sb.ToString().TrimEnd());
        }

        if (string.Equals(entityType, "TraceId", StringComparison.OrdinalIgnoreCase))
        {
            var opCount = await db.OperationLogs.AsNoTracking().CountAsync(a => a.TraceId == rawId, ct);
            var exCount = await db.ExceptionLogs.AsNoTracking().CountAsync(a => a.TraceId == rawId, ct);
            var accessCount = await db.AccessLogs.AsNoTracking().CountAsync(a => a.TraceId == rawId, ct);
            var sysCount = await db.SystemEventLogs.AsNoTracking().CountAsync(a => a.TraceId == rawId, ct);
            if (opCount + exCount + accessCount + sysCount == 0) return null;

            return new AgentContextSnippet(
                ModuleKey: ModuleKey,
                EntityType: "TraceId",
                Title: $"追踪链路 {rawId}",
                SummaryMarkdown: $"- TraceId: `{rawId}`\n- Access: {accessCount} / Operations: {opCount} / Exceptions: {exCount} / SystemEvents: {sysCount}");
        }

        if (string.Equals(entityType, "ClientIp", StringComparison.OrdinalIgnoreCase))
        {
            var accessCount = await db.AccessLogs.AsNoTracking().CountAsync(a => a.ClientIp == rawId, ct);
            var authFailCount = await db.AuthLogs.AsNoTracking().CountAsync(a => a.ClientIp == rawId && !a.IsSuccess, ct);
            var policyDenyCount = await db.PolicyHitLogs.AsNoTracking().CountAsync(a => a.ClientIp == rawId && a.Decision == PolicyDecisions.Deny, ct);
            if (accessCount + authFailCount + policyDenyCount == 0) return null;

            return new AgentContextSnippet(
                ModuleKey: ModuleKey,
                EntityType: "ClientIp",
                Title: $"客户端 IP {rawId}",
                SummaryMarkdown: $"- ClientIp: `{rawId}`\n- AccessLogs: {accessCount} / AuthFailures: {authFailCount} / PolicyDenials: {policyDenyCount}");
        }

        return null;
    }
}
