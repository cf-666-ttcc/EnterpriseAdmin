using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using DotNetCore.CAP;
using EnterpriseAdmin.Agents.Configuration;
using EnterpriseAdmin.Agents.Context;
using EnterpriseAdmin.Agents.Contracts;
using EnterpriseAdmin.Agents.Diagnostics;
using EnterpriseAdmin.Agents.Factory;
using EnterpriseAdmin.Agents.Security;
using EnterpriseAdmin.Api.Common.Authorization;
using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Common.IntegrationEvents;
using EnterpriseAdmin.Api.Common.Modules;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Agents.Dtos;
using EnterpriseAdmin.Api.Modules.Agents.Entities;
using EnterpriseAdmin.Api.Modules.Jobs.Entities;
using EnterpriseAdmin.Api.Modules.Monitoring;
using EnterpriseAdmin.Api.Modules.Monitoring.Contracts;
using EnterpriseAdmin.Api.Modules.Monitoring.Services;
using EnterpriseAdmin.Api.Modules.System.Contracts;
using Hangfire;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;

namespace EnterpriseAdmin.Api.Modules.Agents.Services;

public sealed partial class AgentAlertDiagnosisService(
    AppDbContext db,
    IAuthorizationScopeService authScope,
    IInbox inbox,
    MonitoringQueryAndAlertService monitoring,
    AgentProviderService providerService,
    ISystemSettingsReader settings,
    IOptionsMonitor<AgentProviderOptions> optionsMonitor,
    ILoggerFactory loggerFactory,
    IServiceProvider serviceProvider,
    TimeProvider clock,
    IBackgroundJobClient? hangfire = null,
    IModuleStateProvider? moduleStates = null,
    AgentSkillService? skillService = null,
    AgentUsageService? usageService = null,
    IAgentOpsLogReader? opsLogReader = null)
{
    private static readonly JsonSerializerOptions StorageJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private static readonly JsonSerializerOptions ParseJsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private const string SystemDiagnosisInstructions =
        "你是 EnterpriseAdmin 后台自动运维告警诊断 Agent（只读模式）。" +
        "你的职责是在告警触发后，仅使用只读诊断工具采集最新系统概况、告警详情、近期审计与失败任务，给出客观、可验证的根因分析与处置建议。" +
        "严禁猜测或编造未观测到的指标；严格区分 NotCollected、NoTraffic、IsStale 与真实故障；严格按约定的 JSON Schema 返回结构化结果。";

    public async Task<IReadOnlyList<AgentAlertDiagnosisDto>> ListForAlertAsync(
        Guid userId,
        Guid alertIncidentId,
        CancellationToken ct)
    {
        await authScope.RequirePermissionWithContextAsync(new PermissionScopeQuery(userId, MonitoringModule.Read), ct);

        var rows = await db.AgentAlertDiagnoses.AsNoTracking()
            .Where(d => d.AlertIncidentId == alertIncidentId)
            .OrderByDescending(d => d.CreatedAtUtc)
            .ThenByDescending(d => d.Id)
            .Take(10)
            .ToListAsync(ct);

        return rows.Select(MapDto).ToList();
    }

    public async Task<TriggerAlertDiagnosisResponseDto> TriggerManualAsync(
        Guid userId,
        Guid alertIncidentId,
        string traceId,
        CancellationToken ct)
    {
        var (authContext, _) = await authScope.RequirePermissionWithContextAsync(new PermissionScopeQuery(userId, MonitoringModule.Read), ct);
        await authScope.RequirePermissionWithContextAsync(new PermissionScopeQuery(userId, AgentsModule.Chat), ct);

        var alertExists = await db.AlertIncidents.AsNoTracking()
            .AnyAsync(a => a.Id == alertIncidentId, ct);
        if (!alertExists)
        {
            throw ApiException.NotFound("ALERT_NOT_FOUND", "告警记录不存在");
        }

        var resolution = await providerService.ResolveDefaultClientForBackgroundAsync(ct);
        if (!resolution.IsReady)
        {
            var code = resolution.UnavailableCode ?? "AGENT_NOT_CONFIGURED";
            throw ApiException.Conflict(code, "模型供应商尚未就绪，无法发起异步 AI 告警诊断");
        }

        var nowUtc = clock.GetUtcNow().UtcDateTime;
        var dedupWindowStart = nowUtc.AddMinutes(-5);
        var existingOpen = await db.AgentAlertDiagnoses.AsNoTracking()
            .Where(d => d.AlertIncidentId == alertIncidentId
                && (d.Status == AgentAlertDiagnosisStatus.Pending || d.Status == AgentAlertDiagnosisStatus.Running)
                && d.CreatedAtUtc >= dedupWindowStart)
            .OrderByDescending(d => d.CreatedAtUtc)
            .FirstOrDefaultAsync(ct);

        if (existingOpen is not null)
        {
            return new TriggerAlertDiagnosisResponseDto(
                DiagnosisId: existingOpen.Id,
                AlertIncidentId: alertIncidentId,
                Status: existingOpen.Status,
                Deduplicated: true);
        }

        var record = new AgentAlertDiagnosisRecord
        {
            Id = Guid.CreateVersion7(new DateTimeOffset(nowUtc, TimeSpan.Zero)),
            AlertIncidentId = alertIncidentId,
            TriggerSource = "manual",
            TriggeredByUserId = userId,
            TriggeredByName = authContext.DisplayName,
            Status = AgentAlertDiagnosisStatus.Pending,
            ProviderId = resolution.ProviderId,
            ProviderNameSnapshot = resolution.ProviderName,
            ModelSnapshot = resolution.Model,
            TraceId = traceId,
            CreatedAtUtc = nowUtc
        };

        db.AgentAlertDiagnoses.Add(record);

        await db.SaveChangesAsync(ct);
        hangfire?.Enqueue<AgentAlertDiagnosisJob>(j => j.ExecuteAsync(record.Id, CancellationToken.None));

        return new TriggerAlertDiagnosisResponseDto(
            DiagnosisId: record.Id,
            AlertIncidentId: alertIncidentId,
            Status: record.Status,
            Deduplicated: false);
    }

    public async Task<Guid?> EnqueueAutomaticAsync(
        Guid alertIncidentId,
        string? traceId,
        CancellationToken ct)
    {
        if (moduleStates is not null
            && (!await moduleStates.IsEnabledAsync(AgentsModule.ModuleKey, ct)
                || !await moduleStates.IsEnabledAsync(MonitoringModule.ModuleKey, ct)))
        {
            return null;
        }

        if (!await IsAutoDiagnosisEnabledAsync(ct))
        {
            return null;
        }

        var resolution = await providerService.ResolveDefaultClientForBackgroundAsync(ct);
        if (!resolution.IsReady)
        {
            return null;
        }

        var nowUtc = clock.GetUtcNow().UtcDateTime;
        var dedupWindowStart = nowUtc.AddMinutes(-15);
        var alreadyExists = await db.AgentAlertDiagnoses.AsNoTracking()
            .AnyAsync(d => d.AlertIncidentId == alertIncidentId
                && (d.Status == AgentAlertDiagnosisStatus.Pending || d.Status == AgentAlertDiagnosisStatus.Running)
                && d.CreatedAtUtc >= dedupWindowStart, ct);
        if (alreadyExists)
        {
            return null;
        }

        var record = new AgentAlertDiagnosisRecord
        {
            Id = Guid.CreateVersion7(new DateTimeOffset(nowUtc, TimeSpan.Zero)),
            AlertIncidentId = alertIncidentId,
            TriggerSource = "auto",
            TriggeredByUserId = null,
            TriggeredByName = "system",
            Status = AgentAlertDiagnosisStatus.Pending,
            ProviderId = resolution.ProviderId,
            ProviderNameSnapshot = resolution.ProviderName,
            ModelSnapshot = resolution.Model,
            TraceId = string.IsNullOrWhiteSpace(traceId) ? $"alert-diag:{alertIncidentId:N}" : traceId.Trim(),
            CreatedAtUtc = nowUtc
        };

        db.AgentAlertDiagnoses.Add(record);
        await db.SaveChangesAsync(ct);

        hangfire?.Enqueue<AgentAlertDiagnosisJob>(j => j.ExecuteAsync(record.Id, CancellationToken.None));
        return record.Id;
    }

    public async Task<AgentAlertDiagnosisDto?> ExecuteDiagnosisAsync(Guid diagnosisId, CancellationToken ct)
    {
        var record = await db.AgentAlertDiagnoses.FirstOrDefaultAsync(d => d.Id == diagnosisId, ct);
        if (record is null)
        {
            return null;
        }

        var incident = await db.AlertIncidents.AsNoTracking()
            .FirstOrDefaultAsync(a => a.Id == record.AlertIncidentId, ct);
        if (incident is null)
        {
            record.Status = AgentAlertDiagnosisStatus.Failed;
            record.ErrorCode = "ALERT_NOT_FOUND";
            record.ErrorMessage = "目标告警记录已不存在";
            record.CompletedAtUtc = clock.GetUtcNow().UtcDateTime;
            await db.SaveChangesAsync(ct);
            return MapDto(record);
        }

        record.Status = AgentAlertDiagnosisStatus.Running;
        await db.SaveChangesAsync(ct);

        var sw = Stopwatch.StartNew();
        if (usageService is not null)
        {
            var budget = await usageService.CheckBudgetStatusAsync(record.TriggeredByUserId, ct);
            if (budget.IsExceeded)
            {
                sw.Stop();
                return await MarkFailedAsync(
                    record,
                    "AGENT_TOKEN_BUDGET_EXCEEDED",
                    budget.Reason ?? "已超出日 Token 预算配额，自动诊断已跳过",
                    sw.ElapsedMilliseconds,
                    ct);
            }
        }

        var resolution = await providerService.ResolveDefaultClientForBackgroundAsync(ct);
        if (!resolution.IsReady || resolution.Client?.Resolution.ChatClient is null)
        {
            sw.Stop();
            return await MarkFailedAsync(
                record,
                resolution.UnavailableCode ?? "AGENT_NOT_CONFIGURED",
                "模型供应商当前不可用，无法执行后台告警诊断",
                sw.ElapsedMilliseconds,
                ct);
        }

        record.ProviderId = resolution.ProviderId;
        record.ProviderNameSnapshot = resolution.ProviderName;
        record.ModelSnapshot = resolution.Model;

        try
        {
            var opts = optionsMonitor.CurrentValue;
            var readOnlyTools = BuildReadOnlyDiagnosisTools(ct);
            var systemContext = new SystemDiagnosisUserContext(record.TraceId);
            var extraProviders = new List<Microsoft.Agents.AI.AIContextProvider>
            {
                new HistoricalKnowledgeContextProvider(db, systemContext)
            };
            IReadOnlyList<AgentRunbookItem>? inlineRunbooks = null;
            if (skillService is not null)
            {
                var runbooks = await skillService.LoadPermittedRunbooksAsync(systemContext, ct);
                if (runbooks.Count > 0)
                {
                    inlineRunbooks = runbooks;
                }
            }

            var redactionEnabled = opts.OutputRedactionEnabled;
            var rawRedaction = await settings.TryGetValueAsync(AgentsModule.SettingOutputRedactionEnabled, ct);
            if (bool.TryParse(rawRedaction, out var parsedRedaction))
            {
                redactionEnabled = parsedRedaction;
            }

            var agent = EnterpriseAgentFactory.CreateAgent(
                chatClient: resolution.Client.Resolution.ChatClient,
                userContext: systemContext,
                options: new EnterpriseAgentCreationOptions(
                    Name: "ops-alert-diagnoser",
                    Description: "Read-only proactive alert root-cause diagnosis agent.",
                    Instructions: SystemDiagnosisInstructions,
                    Tools: readOnlyTools,
                    Temperature: Math.Min(resolution.Client.Temperature, 0.2),
                    MaxOutputTokens: Math.Min(resolution.Client.MaxOutputTokens, 2048),
                    MaxToolRounds: Math.Clamp(opts.MaxToolRounds, 2, 8),
                    SkillsDirectory: ResolveSkillsDirectory(opts.SkillsDirectory),
                    ExtraContextProviders: extraProviders,
                    ResponseFormat: ChatResponseFormat.ForJsonSchema<OpsAlertDiagnosisReport>(),
                    EnableSensitiveDataRedaction: redactionEnabled,
                    RunCancellationToken: ct,
                    InlineRunbooks: inlineRunbooks),
                loggerFactory: loggerFactory,
                services: serviceProvider,
                timeProvider: clock);

            var prompt =
                $"请针对告警事件 ID={incident.Id:D} 进行只读根因诊断。\n" +
                $"规则：{incident.RuleName} ({incident.RuleKey})，作用域：{incident.Scope}，级别：{incident.Severity}，状态：{incident.Status}。\n" +
                $"触发原因：{incident.TriggerReason}；观测值：{incident.LastObservedValue} {incident.Unit}（阈值 {incident.ComparisonOperatorSnapshot} {incident.ThresholdSnapshot}）。\n" +
                $"关联 TraceId：{incident.CorrelationTraceId ?? "无"}。\n" +
                "请先调用只读诊断工具核实当前运行概况、告警详情、近期失败任务及关联审计事件，然后以严格符合 JSON Schema 的 JSON 对象输出诊断报告。";

            var response = await agent.RunAsync<OpsAlertDiagnosisReport>(
                prompt,
                serializerOptions: ParseJsonOptions,
                cancellationToken: ct);
            sw.Stop();

            OpsAlertDiagnosisReport? report = null;
            if (!string.IsNullOrWhiteSpace(response.Text) && response.Text.TrimStart().StartsWith('{'))
            {
                try
                {
                    var typedReport = response.Result;
                    if (!string.IsNullOrWhiteSpace(typedReport.Summary)
                        && !string.IsNullOrWhiteSpace(typedReport.ProbableRootCause))
                    {
                        report = typedReport with
                        {
                            Confidence = NormalizeConfidence(typedReport.Confidence),
                            ImpactAssessment = typedReport.ImpactAssessment ?? string.Empty,
                            EvidenceItems = typedReport.EvidenceItems ?? [],
                            RecommendedActions = typedReport.RecommendedActions ?? [],
                            RelatedTraceIds = typedReport.RelatedTraceIds ?? []
                        };
                    }
                }
                catch (JsonException)
                {
                    // Fall back to TryParseReport for compatible gateways returning fenced/wrapped JSON.
                }
            }

            if (report is null && (!TryParseReport(response.Text, out report) || report is null))
            {
                return await MarkFailedAsync(
                    record,
                    "AGENT_DIAGNOSIS_PARSE_FAILED",
                    "模型未能返回符合结构化约束的诊断报告 JSON",
                    sw.ElapsedMilliseconds,
                    ct);
            }

            long? inputTokens = response.Usage?.InputTokenCount;
            long? outputTokens = response.Usage?.OutputTokenCount;
            var completedAtUtc = clock.GetUtcNow().UtcDateTime;

            record.Status = AgentAlertDiagnosisStatus.Succeeded;
            record.Summary = Truncate(report.Summary, 2000);
            record.ProbableRootCause = Truncate(report.ProbableRootCause, 2000);
            record.Confidence = NormalizeConfidence(report.Confidence);
            record.ReportJson = JsonSerializer.Serialize(report, StorageJsonOptions);
            record.ErrorCode = null;
            record.ErrorMessage = null;
            record.InputTokens = inputTokens;
            record.OutputTokens = outputTokens;
            record.DurationMs = sw.ElapsedMilliseconds;
            record.CompletedAtUtc = completedAtUtc;

            await StageMonitoringNotificationsAsync(record, incident.RuleName, completedAtUtc, ct);
            await db.SaveChangesAsync(ct);

            return MapDto(record);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            sw.Stop();
            LogDiagnosisFailed(loggerFactory.CreateLogger<AgentAlertDiagnosisService>(), ex, diagnosisId, record.AlertIncidentId);
            return await MarkFailedAsync(
                record,
                "AGENT_UPSTREAM_ERROR",
                "后台 AI 告警诊断执行失败，请检查模型配置后重试",
                sw.ElapsedMilliseconds,
                ct);
        }
    }

    private async Task<AgentAlertDiagnosisDto> MarkFailedAsync(
        AgentAlertDiagnosisRecord record,
        string errorCode,
        string errorMessage,
        long durationMs,
        CancellationToken ct)
    {
        var completedAtUtc = clock.GetUtcNow().UtcDateTime;
        record.Status = AgentAlertDiagnosisStatus.Failed;
        record.ErrorCode = errorCode;
        record.ErrorMessage = Truncate(errorMessage, 1000);
        record.DurationMs = durationMs;
        record.CompletedAtUtc = completedAtUtc;

        await db.SaveChangesAsync(ct);
        return MapDto(record);
    }

    private async Task StageMonitoringNotificationsAsync(
        AgentAlertDiagnosisRecord record,
        string ruleName,
        DateTime completedAtUtc,
        CancellationToken ct)
    {
        var grantUserIds = await (
            from grant in db.RolePermissionGrants.AsNoTracking()
            join membership in db.UserRoles.AsNoTracking() on grant.RoleId equals membership.RoleId
            join user in db.Users.AsNoTracking() on membership.UserId equals user.Id
            where grant.PermissionCode == MonitoringModule.Read && user.IsActive
            select user.Id
        ).Distinct().ToListAsync(ct);

        var sysAdminUserIds = await (
            from role in db.Roles.AsNoTracking()
            join membership in db.UserRoles.AsNoTracking() on role.Id equals membership.RoleId
            join user in db.Users.AsNoTracking() on membership.UserId equals user.Id
            where role.NormalizedName == "SYSTEMADMIN" && user.IsActive
            select user.Id
        ).Distinct().ToListAsync(ct);

        var recipients = grantUserIds.Union(sysAdminUserIds).ToList();
        if (recipients.Count == 0)
        {
            return;
        }

        var eventKey = $"agent-alert-diagnosis-{record.Id:N}";
        var alreadyNotified = await inbox.GetRecipientsAsync(eventKey, ct);
        var message = new NotificationMessage(
            "agent.alert_diagnosis.completed",
            new Dictionary<string, string>
            {
                ["ruleName"] = ruleName,
                ["confidence"] = record.Confidence ?? "Medium",
                ["summary"] = Truncate(record.Summary ?? string.Empty, 140)
            });

        var linkUrl = $"/operations/alerts?alertId={record.AlertIncidentId:D}";
        foreach (var recipientId in recipients.Except(alreadyNotified))
        {
            inbox.Stage(new StageNotificationCommand(recipientId, string.Empty, message, linkUrl, eventKey, completedAtUtc));
        }
    }

    private List<AITool> BuildReadOnlyDiagnosisTools(CancellationToken ct)
    {
        [Description("Get live operational health overview including database, storage, API P95/5xx, and background job queues.")]
        async Task<string> GetOperationalOverview()
        {
            var overview = await monitoring.GetOverviewAsync(ct);
            return JsonSerializer.Serialize(overview, StorageJsonOptions);
        }

        [Description("Get full details of a specific alert incident by alertId GUID.")]
        async Task<string> GetAlertDetail([Description("Alert incident GUID")] string alertId)
        {
            if (!Guid.TryParse(alertId?.Trim(), out var parsedId))
            {
                return "Invalid alertId GUID.";
            }

            try
            {
                var detail = await monitoring.GetAlertDetailAsync(parsedId, ct);
                return JsonSerializer.Serialize(detail, StorageJsonOptions);
            }
            catch (ApiException ex)
            {
                return $"Tool error ({ex.Code}): {ex.Title}";
            }
        }

        [Description("List recent failed background jobs within the last 24 hours.")]
        async Task<string> ListRecentFailedJobs()
        {
            var sinceUtc = clock.GetUtcNow().UtcDateTime.AddHours(-24);
            var failed = await db.Jobs.AsNoTracking()
                .Where(j => j.Status == BackgroundJobStatus.Failed && j.CreatedAtUtc >= sinceUtc)
                .OrderByDescending(j => j.CreatedAtUtc)
                .Take(10)
                .Select(j => new { j.Id, j.JobType, j.ErrorMessage, j.CorrelationId, j.CreatedAtUtc })
                .ToListAsync(ct);
            var sanitized = failed.Select(j => new
            {
                j.Id,
                j.JobType,
                ErrorSummary = SafeErrorSummary.SanitizeNullable(j.ErrorMessage, SafeErrorSummary.GenericJobExecutionFailure),
                j.CorrelationId,
                j.CreatedAtUtc
            });
            return JsonSerializer.Serialize(sanitized, StorageJsonOptions);
        }

        [Description("Search recent operation and audit logs by optional traceId or action substring within the last 24 hours.")]
        async Task<string> SearchRecentAuditEvents(
            [Description("Optional exact TraceId to correlate")] string? traceId = null,
            [Description("Optional action substring filter")] string? action = null)
        {
            if (opsLogReader is null)
            {
                return "[]";
            }

            var sinceUtc = clock.GetUtcNow().UtcDateTime.AddHours(-24);
            var rows = await opsLogReader.QueryRecentOperationLogsAsync(
                sinceUtc, traceId, action, onlyAbnormal: false, limit: 10, ct);
            return JsonSerializer.Serialize(rows, StorageJsonOptions);
        }

        return
        [
            AIFunctionFactory.Create(GetOperationalOverview, name: "get_operational_overview"),
            AIFunctionFactory.Create(GetAlertDetail, name: "get_alert_detail"),
            AIFunctionFactory.Create(ListRecentFailedJobs, name: "list_recent_failed_jobs"),
            AIFunctionFactory.Create(SearchRecentAuditEvents, name: "search_recent_audit_events")
        ];
    }

    private async Task<bool> IsAutoDiagnosisEnabledAsync(CancellationToken ct)
    {
        var fallback = optionsMonitor.CurrentValue.AutoDiagnoseAlerts;
        var raw = await settings.TryGetValueAsync(AgentsModule.SettingAutoDiagnoseAlerts, ct);
        return bool.TryParse(raw, out var parsed) ? parsed : fallback;
    }

    public static bool TryParseReport(string? rawText, out OpsAlertDiagnosisReport? report)
    {
        report = null;
        if (string.IsNullOrWhiteSpace(rawText))
        {
            return false;
        }

        var candidate = rawText.Trim();
        if (candidate.StartsWith("```", StringComparison.Ordinal))
        {
            var firstNewline = candidate.IndexOf('\n');
            var lastFence = candidate.LastIndexOf("```", StringComparison.Ordinal);
            if (firstNewline > 0 && lastFence > firstNewline)
            {
                candidate = candidate[(firstNewline + 1)..lastFence].Trim();
            }
        }
        else
        {
            var start = candidate.IndexOf('{');
            var end = candidate.LastIndexOf('}');
            if (start >= 0 && end > start)
            {
                candidate = candidate[start..(end + 1)];
            }
        }

        try
        {
            var parsed = JsonSerializer.Deserialize<OpsAlertDiagnosisReport>(candidate, ParseJsonOptions);
            if (parsed is null
                || string.IsNullOrWhiteSpace(parsed.Summary)
                || string.IsNullOrWhiteSpace(parsed.ProbableRootCause))
            {
                return false;
            }

            report = parsed with
            {
                Confidence = NormalizeConfidence(parsed.Confidence),
                ImpactAssessment = parsed.ImpactAssessment ?? string.Empty,
                EvidenceItems = parsed.EvidenceItems ?? [],
                RecommendedActions = parsed.RecommendedActions ?? [],
                RelatedTraceIds = parsed.RelatedTraceIds ?? []
            };
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static string NormalizeConfidence(string? raw)
    {
        if (string.Equals(raw?.Trim(), "High", StringComparison.OrdinalIgnoreCase))
        {
            return "High";
        }

        if (string.Equals(raw?.Trim(), "Low", StringComparison.OrdinalIgnoreCase))
        {
            return "Low";
        }

        return "Medium";
    }

    private static string? ResolveSkillsDirectory(string? configured) =>
        string.IsNullOrWhiteSpace(configured)
            ? Path.Combine(AppContext.BaseDirectory, "Skills")
            : configured.Trim();

    private static string Truncate(string value, int maxLength) =>
        value.Length <= maxLength ? value : $"{value[..maxLength]}...";

    private static AgentAlertDiagnosisDto MapDto(AgentAlertDiagnosisRecord r)
    {
        OpsAlertDiagnosisReport? parsed = null;
        if (!string.IsNullOrWhiteSpace(r.ReportJson))
        {
            parsed = JsonSerializer.Deserialize<OpsAlertDiagnosisReport>(r.ReportJson, ParseJsonOptions);
        }

        return new AgentAlertDiagnosisDto(
            Id: r.Id,
            AlertIncidentId: r.AlertIncidentId,
            TriggerSource: r.TriggerSource,
            TriggeredByName: r.TriggeredByName,
            Status: r.Status,
            ProviderNameSnapshot: r.ProviderNameSnapshot,
            ModelSnapshot: r.ModelSnapshot,
            Summary: r.Summary,
            ProbableRootCause: r.ProbableRootCause,
            Confidence: r.Confidence,
            ImpactAssessment: parsed?.ImpactAssessment,
            EvidenceItems: parsed?.EvidenceItems ?? [],
            RecommendedActions: parsed?.RecommendedActions ?? [],
            RelatedTraceIds: parsed?.RelatedTraceIds ?? [],
            ErrorCode: r.ErrorCode,
            ErrorMessage: r.ErrorMessage,
            InputTokens: r.InputTokens,
            OutputTokens: r.OutputTokens,
            DurationMs: r.DurationMs,
            TraceId: r.TraceId,
            CreatedAtUtc: r.CreatedAtUtc,
            CompletedAtUtc: r.CompletedAtUtc);
    }

    private sealed class SystemDiagnosisUserContext(string traceId) : IAgentUserContext
    {
        private static readonly HashSet<string> ReadOnlyPerms = new(StringComparer.Ordinal)
        {
            MonitoringModule.Read,
            "logging.read"
        };

        public Guid UserId => Guid.Empty;
        public string UserName => "system-diagnoser";
        public string DisplayName => "System Alert Diagnoser";
        public string TenantId => "default";
        public Guid? DepartmentId => null;
        public string TraceId => traceId;
        public IReadOnlySet<string> Permissions => ReadOnlyPerms;
        public bool HasPermission(string permissionCode) => ReadOnlyPerms.Contains(permissionCode);
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Background alert diagnosis {DiagnosisId} for alert {AlertIncidentId} failed")]
    private static partial void LogDiagnosisFailed(ILogger logger, Exception ex, Guid diagnosisId, Guid alertIncidentId);
}

public sealed class AgentAlertDiagnosisJob(AgentAlertDiagnosisService diagnosisService)
{
    public Task ExecuteAsync(Guid diagnosisId, CancellationToken ct) =>
        diagnosisService.ExecuteDiagnosisAsync(diagnosisId, ct);
}

internal sealed class AlertTriggeredDiagnosisHandler(AgentAlertDiagnosisService diagnosisService)
    : IIntegrationEventSubscriber<AlertIncidentTriggered>, ICapSubscribe
{
    [CapSubscribe(AlertIncidentTriggered.EventType)]
    public Task HandleCapAsync(AlertIncidentTriggered message, [FromCap] CapHeader headers, CancellationToken ct) =>
        HandleAsync(message, IntegrationEventScope.FromCapHeaders(AlertIncidentTriggered.EventName, headers), ct);

    public async Task HandleAsync(AlertIncidentTriggered message, IntegrationEventContext context, CancellationToken ct)
    {
        using var activity = IntegrationEventScope.StartConsumerActivity(context);
        await diagnosisService.EnqueueAutomaticAsync(message.AlertIncidentId, message.TraceId ?? context.CorrelationId, ct);
    }
}
