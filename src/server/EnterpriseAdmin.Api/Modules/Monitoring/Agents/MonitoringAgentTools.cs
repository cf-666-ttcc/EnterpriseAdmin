using System.ComponentModel;
using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using EnterpriseAdmin.Agents.Contracts;
using EnterpriseAdmin.Agents.Factory;
using EnterpriseAdmin.Agents.Security;
using EnterpriseAdmin.Api.Common.Authorization;
using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Modules.Monitoring.Dtos;
using EnterpriseAdmin.Api.Modules.Monitoring.Services;
using Microsoft.Extensions.AI;

namespace EnterpriseAdmin.Api.Modules.Monitoring.Agents;

public sealed class MonitoringAgentTools(
    IAuthorizationScopeService authScope,
    MonitoringQueryAndAlertService monitoring)
{
    private static readonly JsonSerializerOptions CompactJson = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public async Task<string> GetOperationalOverviewAsync(IAgentUserContext user, CancellationToken ct)
    {
        if (!await HasLivePermissionAsync(user.UserId, MonitoringModule.Read, ct))
        {
            return Deny(MonitoringModule.Read);
        }

        var overview = await monitoring.GetOverviewAsync(ct);
        return Serialize(overview);
    }

    public async Task<string> ListAlertsAsync(
        IAgentUserContext user,
        string? status,
        string? severity,
        string? ruleKey,
        string? keyword,
        int limit,
        CancellationToken ct)
    {
        if (!await HasLivePermissionAsync(user.UserId, MonitoringModule.Read, ct))
        {
            return Deny(MonitoringModule.Read);
        }

        var pageSize = Math.Clamp(limit, 1, 20);
        var paged = await monitoring.ListAlertsAsync(
            new AlertListQuery(Page: 1, PageSize: pageSize, Status: status, Severity: severity, RuleKey: ruleKey, Scope: null, Keyword: keyword), ct);
        return Serialize(new
        {
            paged.Total,
            ReturnedCount = paged.Items.Count,
            paged.Items
        });
    }

    public async Task<string> GetAlertDetailAsync(IAgentUserContext user, string alertId, CancellationToken ct)
    {
        if (!await HasLivePermissionAsync(user.UserId, MonitoringModule.Read, ct))
        {
            return Deny(MonitoringModule.Read);
        }

        if (!Guid.TryParse(alertId?.Trim(), out var parsedId))
        {
            return "Invalid argument: alertId must be a valid GUID.";
        }

        try
        {
            var detail = await monitoring.GetAlertDetailAsync(parsedId, ct);
            return Serialize(detail);
        }
        catch (ApiException ex)
        {
            return $"Tool error ({ex.Code}): {ex.Title}";
        }
    }

    public async Task<string> AcknowledgeAlertAsync(
        IAgentUserContext user,
        string alertId,
        string rowVersion,
        string? note,
        CancellationToken ct)
    {
        if (!await HasLivePermissionAsync(user.UserId, MonitoringModule.AlertsHandle, ct))
        {
            return Deny(MonitoringModule.AlertsHandle);
        }

        if (!Guid.TryParse(alertId?.Trim(), out var parsedId))
        {
            return "Invalid argument: alertId must be a valid GUID.";
        }

        if (string.IsNullOrWhiteSpace(rowVersion))
        {
            return "Invalid argument: rowVersion is required. Call get_alert_detail first to obtain the latest rowVersion.";
        }

        try
        {
            var updated = await monitoring.AcknowledgeAlertAsync(
                new AcknowledgeAlertCommand(
                    parsedId,
                    new AcknowledgeAlertRequest(note, rowVersion.Trim()),
                    user.UserId,
                    user.TraceId),
                ct);
            return Serialize(new
            {
                updated.Id,
                updated.RuleKey,
                updated.RuleName,
                updated.Status,
                updated.AcknowledgedByName,
                updated.AcknowledgedAtUtc,
                updated.AcknowledgeNote,
                updated.RowVersion
            });
        }
        catch (ApiException ex)
        {
            return $"Tool error ({ex.Code}): {ex.Title}";
        }
    }

    private async Task<bool> HasLivePermissionAsync(Guid userId, string permissionCode, CancellationToken ct)
    {
        var userContext = await authScope.GetCurrentUserContextAsync(userId, ct);
        return userContext.PermissionCodes.Contains(permissionCode, StringComparer.Ordinal);
    }

    private static string Deny(string requiredPermission) =>
        $"Access denied: missing required permission '{requiredPermission}'.";

    private static string Serialize(object value) =>
        JsonSerializer.Serialize(value, CompactJson);
}

public sealed class MonitoringAgentToolProvider(MonitoringAgentTools tools) : IAgentToolCatalogProvider
{
    internal static readonly IReadOnlyList<ModuleAgentToolSpec> DeclaredSpecs =
    [
        new("get_operational_overview", "monitoring", MonitoringModule.Read, false, "获取当前系统运行概况，包含服务存活、数据库与文件存储探针、API 5xx/P95、后台任务队列及告警汇总。"),
        new("list_alerts", "monitoring", MonitoringModule.Read, false, "按状态（Active/Acknowledged/Resolved）、级别（Critical/Warning/Info）、规则键或关键字查询站内告警列表。"),
        new("get_alert_detail", "monitoring", MonitoringModule.Read, false, "根据告警 ID 查询告警详情、触发阈值快照、当前评估状态及 F11 审计追踪关联标识。"),
        new("acknowledge_alert", "monitoring", MonitoringModule.AlertsHandle, true, "确认一条活动中的告警事件（写操作，受 HITL 人工审批与并发版本保护）。")
    ];

    private static readonly IReadOnlyList<AgentToolCatalogItem> CatalogItems = DeclaredSpecs
        .Select(s => new AgentToolCatalogItem(s.Name, s.Description ?? s.Name, s.RequiredPermission, s.IsWriteOperation, s.Category, MonitoringModule.ModuleKey))
        .ToList();

    public string OwnerModuleKey => MonitoringModule.ModuleKey;

    public IReadOnlyList<AgentToolCatalogItem> DescribeTools() => CatalogItems;

    public IReadOnlyList<AgentToolDescriptor> CreateTools(
        IAgentUserContext userContext,
        IReadOnlySet<string>? allowedToolNames,
        bool requireApprovalForWriteTools)
    {
        bool IsAllowed(string name) => allowedToolNames is null || allowedToolNames.Contains(name);
        var list = new List<AgentToolDescriptor>();

        if (userContext.HasPermission(MonitoringModule.Read))
        {
            if (IsAllowed("get_operational_overview"))
            {
                list.Add(ReadTool(
                    "get_operational_overview",
                    DeclaredSpecs[0].Description!,
                    MonitoringModule.Read,
                    AIFunctionFactory.Create(
                        (CancellationToken ct) => tools.GetOperationalOverviewAsync(userContext, ct),
                        name: "get_operational_overview",
                        description: "Gets live operational overview: service liveness, database/storage probes, API 5xx/4xx/P95 metrics, Hangfire queue backlog, and alert summary.")));
            }

            if (IsAllowed("list_alerts"))
            {
                list.Add(ReadTool(
                    "list_alerts",
                    DeclaredSpecs[1].Description!,
                    MonitoringModule.Read,
                    AIFunctionFactory.Create(
                        (
                            [Description("Optional alert status filter: Active, Acknowledged, or Resolved.")] string? status = null,
                            [Description("Optional severity filter: Critical, Warning, or Info.")] string? severity = null,
                            [Description("Optional alert rule key filter.")] string? ruleKey = null,
                            [Description("Optional keyword filter matching rule name, scope, or trigger reason.")] string? keyword = null,
                            [Description("Maximum number of alerts to return (1-20, default 10).")] int limit = 10,
                            CancellationToken ct = default) =>
                            tools.ListAlertsAsync(userContext, status, severity, ruleKey, keyword, limit <= 0 ? 10 : limit, ct),
                        name: "list_alerts",
                        description: "Lists operational alerts filtered by status, severity, ruleKey, or keyword (max 20 items).")));
            }

            if (IsAllowed("get_alert_detail"))
            {
                list.Add(ReadTool(
                    "get_alert_detail",
                    DeclaredSpecs[2].Description!,
                    MonitoringModule.Read,
                    AIFunctionFactory.Create(
                        ([Description("The GUID of the alert incident.")] string alertId, CancellationToken ct) =>
                            tools.GetAlertDetailAsync(userContext, alertId, ct),
                        name: "get_alert_detail",
                        description: "Gets full alert incident details including threshold snapshots, audit correlation reference, and RowVersion.")));
            }
        }

        if (userContext.HasPermission(MonitoringModule.AlertsHandle) && IsAllowed("acknowledge_alert"))
        {
            var ackFn = AIFunctionFactory.Create(
                (
                    [Description("The GUID of the alert incident to acknowledge.")] string alertId,
                    [Description("The latest concurrency RowVersion obtained from get_alert_detail.")] string rowVersion,
                    [Description("Optional operator acknowledgement note (max 500 chars).")] string? note = null,
                    CancellationToken ct = default) =>
                    tools.AcknowledgeAlertAsync(userContext, alertId, rowVersion, note, ct),
                name: "acknowledge_alert",
                description: "Acknowledges an active alert incident with an optional note. Requires alerts.handle permission and latest rowVersion.");

            list.Add(new AgentToolDescriptor(
                Tool: EnterpriseAgentFactory.WrapWriteTool(ackFn, requireApprovalForWriteTools),
                Metadata: new AgentToolMetadata(
                    Name: "acknowledge_alert",
                    Description: DeclaredSpecs[3].Description!,
                    RequiredPermission: MonitoringModule.AlertsHandle,
                    RequiresApproval: requireApprovalForWriteTools,
                    Category: "monitoring")));
        }

        return list;
    }

    private static AgentToolDescriptor ReadTool(string name, string description, string requiredPermission, AIFunction fn) =>
        new(fn, new AgentToolMetadata(name, description, requiredPermission, false, "monitoring"));
}

public sealed class MonitoringAgentContextEnricher(
    IAuthorizationScopeService authScope,
    MonitoringQueryAndAlertService monitoring) : IAgentContextEnricher
{
    public string ModuleKey => MonitoringModule.ModuleKey;

    public bool CanHandle(string? entityType) =>
        string.Equals(entityType, "AlertIncident", StringComparison.OrdinalIgnoreCase);

    public async Task<AgentContextSnippet?> EnrichAsync(
        AgentPageContext pageContext,
        IAgentUserContext userContext,
        CancellationToken ct)
    {
        if (!Guid.TryParse(pageContext.EntityId?.Trim(), out var alertId))
        {
            return null;
        }

        var liveUser = await authScope.GetCurrentUserContextAsync(userContext.UserId, ct);
        if (!liveUser.PermissionCodes.Contains(MonitoringModule.Read, StringComparer.Ordinal))
        {
            return null;
        }

        AlertIncidentDetailDto detail;
        try
        {
            detail = await monitoring.GetAlertDetailAsync(alertId, ct);
        }
        catch (ApiException)
        {
            return null;
        }

        var sb = new StringBuilder();
        sb.AppendLine(CultureInfo.InvariantCulture, $"- AlertId: {detail.Id:D}");
        sb.AppendLine(CultureInfo.InvariantCulture, $"- Rule: {detail.RuleName} (`{detail.RuleKey}`)");
        sb.AppendLine(CultureInfo.InvariantCulture, $"- Severity / Status: {detail.Severity} / {detail.Status}");
        sb.AppendLine(CultureInfo.InvariantCulture, $"- Scope / Metric: {detail.Scope} / {detail.MetricKey}");
        sb.AppendLine(CultureInfo.InvariantCulture, $"- TriggerReason: {detail.TriggerReason}");
        sb.AppendLine(CultureInfo.InvariantCulture, $"- RowVersion: {detail.RowVersion}");
        if (!string.IsNullOrWhiteSpace(detail.AuditCorrelation.TraceId))
        {
            sb.AppendLine(CultureInfo.InvariantCulture, $"- TraceId: {detail.AuditCorrelation.TraceId}");
        }

        return new AgentContextSnippet(
            ModuleKey: ModuleKey,
            EntityType: "AlertIncident",
            Title: $"告警 {detail.RuleName} ({detail.Severity})",
            SummaryMarkdown: sb.ToString().TrimEnd());
    }
}
