using System.ComponentModel;
using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using EnterpriseAdmin.Agents.Contracts;
using EnterpriseAdmin.Agents.Security;
using EnterpriseAdmin.Api.Common.Authorization;
using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Logging.Api;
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
            query = query.Where(a => a.Outcome != "Success");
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

    internal static readonly IReadOnlyList<ModuleAgentToolSpec> DeclaredSpecs =
    [
        new("search_audit_events", "logging", LoggingModule.Read, false, "按动作关键字、TraceId、结果与回溯时间（最长 90 天）检索近期脱敏操作与审计日志（最多 20 条）。"),
        new("lookup_audit_trace", "logging", LoggingModule.Read, false, "按关联类型（TraceId/OperationLog/BackgroundJob 等）查询跨模块全链路追踪与关联日志。")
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

        if (IsAllowed("search_audit_events"))
        {
            list.Add(new AgentToolDescriptor(
                AIFunctionFactory.Create(
                    (
                        [Description("Optional substring filter for operation/audit action (e.g. alerts., jobs., cache.).")] string? action = null,
                        [Description("Optional exact W3C TraceId to correlate events.")] string? traceId = null,
                        [Description("Optional outcome filter: Success, Denied, or Failed.")] string? outcome = null,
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
                new AgentToolMetadata("search_audit_events", DeclaredSpecs[0].Description!, LoggingModule.Read, false, "logging")));
        }

        if (IsAllowed("lookup_audit_trace"))
        {
            list.Add(new AgentToolDescriptor(
                AIFunctionFactory.Create(
                    (
                        [Description("Reference type, e.g. TraceId, OperationLog, AuditEvent, or BackgroundJob.")] string refType,
                        [Description("Reference ID (TraceId string or resource GUID).")] string refId,
                        CancellationToken ct) =>
                        tools.LookupAuditTraceAsync(userContext, refType, refId, ct),
                    name: "lookup_audit_trace",
                    description: "Looks up cross-module correlated log trace and execution history by reference type and ID."),
                new AgentToolMetadata("lookup_audit_trace", DeclaredSpecs[1].Description!, LoggingModule.Read, false, "logging")));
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
        || string.Equals(entityType, "TraceId", StringComparison.OrdinalIgnoreCase);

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

        if ((string.Equals(pageContext.EntityType, "OperationLog", StringComparison.OrdinalIgnoreCase)
                || string.Equals(pageContext.EntityType, "AuditEvent", StringComparison.OrdinalIgnoreCase))
            && Guid.TryParse(pageContext.EntityId.Trim(), out var eventId))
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
                    a.TraceId,
                    a.CreatedAtUtc
                })
                .FirstOrDefaultAsync(ct);

            if (evt is null)
            {
                return null;
            }

            var sb = new StringBuilder();
            sb.AppendLine(CultureInfo.InvariantCulture, $"- OperationLogId: {evt.Id:D}");
            sb.AppendLine(CultureInfo.InvariantCulture, $"- Action / Outcome: `{evt.Action}` ({evt.LocalizedTitle}) / {evt.Outcome}");
            sb.AppendLine(CultureInfo.InvariantCulture, $"- Actor: {evt.ActorName}");
            sb.AppendLine(CultureInfo.InvariantCulture, $"- Resource: {evt.ResourceType} ({evt.ResourceId})");
            sb.AppendLine(CultureInfo.InvariantCulture, $"- TraceId: {evt.TraceId}");
            sb.AppendLine(CultureInfo.InvariantCulture, $"- CreatedAtUtc: {evt.CreatedAtUtc:O}");

            return new AgentContextSnippet(
                ModuleKey: ModuleKey,
                EntityType: "OperationLog",
                Title: $"操作日志 {evt.LocalizedTitle} ({evt.Outcome})",
                SummaryMarkdown: sb.ToString().TrimEnd());
        }

        if (string.Equals(pageContext.EntityType, "TraceId", StringComparison.OrdinalIgnoreCase))
        {
            var tid = pageContext.EntityId.Trim();
            var count = await db.OperationLogs.AsNoTracking().CountAsync(a => a.TraceId == tid, ct);
            if (count == 0)
            {
                return null;
            }

            return new AgentContextSnippet(
                ModuleKey: ModuleKey,
                EntityType: "TraceId",
                Title: $"追踪链路 {tid}",
                SummaryMarkdown: $"- TraceId: `{tid}`\n- MatchingOperationLogs: {count}");
        }

        return null;
    }
}
