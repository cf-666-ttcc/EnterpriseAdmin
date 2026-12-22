using System.ComponentModel;
using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using EnterpriseAdmin.Agents.Configuration;
using EnterpriseAdmin.Agents.Contracts;
using EnterpriseAdmin.Agents.Security;
using EnterpriseAdmin.Agents.Workflows;
using EnterpriseAdmin.Api.Common.Authorization;
using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Common.Modules;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Agents.Dtos;
using EnterpriseAdmin.Api.Modules.Agents.Entities;
using EnterpriseAdmin.Api.Modules.Jobs.Contracts;
using EnterpriseAdmin.Api.Modules.Jobs.Entities;
using EnterpriseAdmin.Api.Modules.Monitoring;
using EnterpriseAdmin.Api.Modules.Monitoring.Dtos;
using EnterpriseAdmin.Api.Modules.Monitoring.Services;
using EnterpriseAdmin.Api.Modules.System.Contracts;
using Hangfire;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;

namespace EnterpriseAdmin.Api.Modules.Agents.Services;

public sealed partial class AgentOpsDigestService(
    AppDbContext db,
    IAuthorizationScopeService authScope,
    IInbox inbox,
    AgentProviderService providerService,
    AgentUsageService usageService,
    MonitoringQueryAndAlertService monitoring,
    IBackgroundJobClient backgroundJobs,
    ISystemSettingsReader settings,
    IOptionsMonitor<AgentProviderOptions> optionsMonitor,
    ILoggerFactory loggerFactory,
    IServiceProvider serviceProvider,
    TimeProvider clock,
    IModuleStateProvider? moduleStates = null,
    IAgentOpsLogReader? opsLogReader = null)
{
    public const string TemplateKey = "agent.daily_health_digest";

    private static readonly JsonSerializerOptions StorageJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public async Task<IReadOnlyList<AgentOpsDigestSummaryDto>> ListAsync(Guid userId, int limit, CancellationToken ct)
    {
        await authScope.RequirePermissionWithContextAsync(new PermissionScopeQuery(userId, MonitoringModule.Read), ct);
        var clamped = Math.Clamp(limit <= 0 ? 30 : limit, 1, 100);
        var rows = await db.AgentOpsDigests.AsNoTracking()
            .OrderByDescending(x => x.CreatedAtUtc)
            .ThenByDescending(x => x.Id)
            .Take(clamped)
            .ToListAsync(ct);

        return rows.Select(MapSummary).ToList();
    }

    public async Task<AgentOpsDigestDetailDto> GetDetailAsync(Guid userId, Guid digestId, CancellationToken ct)
    {
        await authScope.RequirePermissionWithContextAsync(new PermissionScopeQuery(userId, MonitoringModule.Read), ct);
        var row = await db.AgentOpsDigests.AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == digestId, ct)
            ?? throw ApiException.NotFound("AGENT_DIGEST_NOT_FOUND", "运维巡检日报记录不存在");

        return MapDetail(row);
    }

    public async Task<TriggerOpsDigestResponseDto> TriggerManualAsync(
        Guid userId,
        string traceId,
        CancellationToken ct)
    {
        var (actor, _) = await authScope.RequirePermissionWithContextAsync(new PermissionScopeQuery(userId, AgentsModule.Manage), ct);
        if (!actor.PermissionCodes.Contains(MonitoringModule.Read))
        {
            throw ApiException.Forbidden("PERMISSION_DENIED", "发起运维巡检工作流需要 monitoring.read 权限");
        }

        await usageService.EnsureWithinBudgetAsync(userId, ct);

        var inFlight = await db.AgentOpsDigests.AsNoTracking()
            .Where(x => x.Status == AgentOpsDigestStatus.Pending || x.Status == AgentOpsDigestStatus.Running)
            .OrderByDescending(x => x.CreatedAtUtc)
            .FirstOrDefaultAsync(ct);

        if (inFlight is not null)
        {
            return new TriggerOpsDigestResponseDto(inFlight.Id, inFlight.Status, Deduplicated: true);
        }

        var nowUtc = clock.GetUtcNow().UtcDateTime;
        var record = new AgentOpsDigestRecord
        {
            Id = Guid.CreateVersion7(),
            TriggerSource = "Manual",
            TriggeredByUserId = actor.UserId,
            TriggeredByName = actor.DisplayName,
            Status = AgentOpsDigestStatus.Pending,
            Title = $"运维健康巡检报告（{nowUtc:yyyy-MM-dd HH:mm} UTC）",
            TraceId = traceId,
            CreatedAtUtc = nowUtc
        };

        db.AgentOpsDigests.Add(record);
        await db.SaveChangesAsync(ct);
        backgroundJobs.Enqueue<AgentOpsDigestJob>(job => job.ExecuteAsync(record.Id, CancellationToken.None));

        return new TriggerOpsDigestResponseDto(record.Id, record.Status, Deduplicated: false);
    }

    public async Task<Guid?> EnqueueScheduledAsync(string traceId, CancellationToken ct)
    {
        if (moduleStates is not null
            && (!await moduleStates.IsEnabledAsync(AgentsModule.ModuleKey, ct)
                || !await moduleStates.IsEnabledAsync(MonitoringModule.ModuleKey, ct)))
        {
            return null;
        }

        var hasInFlight = await db.AgentOpsDigests.AsNoTracking()
            .AnyAsync(x => x.Status == AgentOpsDigestStatus.Pending || x.Status == AgentOpsDigestStatus.Running, ct);
        if (hasInFlight)
        {
            return null;
        }

        var nowUtc = clock.GetUtcNow().UtcDateTime;
        var record = new AgentOpsDigestRecord
        {
            Id = Guid.CreateVersion7(),
            TriggerSource = "Scheduled",
            TriggeredByUserId = null,
            TriggeredByName = "scheduler",
            Status = AgentOpsDigestStatus.Pending,
            Title = $"定时运维健康巡检日报（{nowUtc:yyyy-MM-dd} UTC）",
            TraceId = traceId,
            CreatedAtUtc = nowUtc
        };

        db.AgentOpsDigests.Add(record);
        await db.SaveChangesAsync(ct);
        backgroundJobs.Enqueue<AgentOpsDigestJob>(job => job.ExecuteAsync(record.Id, CancellationToken.None));
        return record.Id;
    }

    public async Task<AgentOpsDigestDetailDto?> ExecuteDigestAsync(Guid digestId, CancellationToken ct)
    {
        var record = await db.AgentOpsDigests.FirstOrDefaultAsync(x => x.Id == digestId, ct);
        if (record is null)
        {
            return null;
        }

        if (record.Status is AgentOpsDigestStatus.Succeeded or AgentOpsDigestStatus.Failed)
        {
            return MapDetail(record);
        }

        record.Status = AgentOpsDigestStatus.Running;
        await db.SaveChangesAsync(ct);

        var budgetCheck = await usageService.CheckBudgetStatusAsync(record.TriggeredByUserId, ct);
        if (budgetCheck.IsExceeded)
        {
            return await MarkFailedAsync(
                record,
                "AGENT_TOKEN_BUDGET_EXCEEDED",
                budgetCheck.Reason ?? "已超出日 Token 预算配额，本次巡检已跳过",
                durationMs: 0,
                ct);
        }

        var resolution = await providerService.ResolveDefaultClientForBackgroundAsync(ct);
        if (!resolution.IsReady || resolution.Client?.Resolution.ChatClient is null)
        {
            return await MarkFailedAsync(
                record,
                resolution.UnavailableCode ?? "AGENT_NOT_CONFIGURED",
                "模型供应商当前不可用，无法执行多阶段运维巡检工作流",
                durationMs: 0,
                ct);
        }

        record.ProviderId = resolution.ProviderId;
        record.ProviderNameSnapshot = resolution.ProviderName;
        record.ModelSnapshot = resolution.Model;

        try
        {
            var opts = optionsMonitor.CurrentValue;
            var maxRounds = Math.Clamp(opts.MaxToolRounds, 2, 10);
            var rawRounds = await settings.TryGetValueAsync(AgentsModule.SettingMaxToolRounds, ct);
            if (int.TryParse(rawRounds, CultureInfo.InvariantCulture, out var parsedRounds) && parsedRounds is >= 2 and <= 10)
            {
                maxRounds = parsedRounds;
            }

            var readOnlyTools = BuildReadOnlyDigestTools(ct);
            var systemContext = new SystemDigestUserContext(record.TraceId);
            var nowUtc = clock.GetUtcNow().UtcDateTime;
            var prompt =
                $"请执行 {nowUtc:yyyy-MM-dd HH:mm} UTC 的 EnterpriseAdmin 系统只读运维与审计健康巡检。" +
                "依次采集当前运行概况、活跃告警、失败后台任务与近期异常审计事件，生成经证据核验的简体中文巡检报告。";

            var result = await OpsDigestWorkflow.RunAsync(
                chatClient: resolution.Client.Resolution.ChatClient,
                userContext: systemContext,
                readOnlyTools: readOnlyTools,
                prompt: prompt,
                temperature: resolution.Client.Temperature,
                maxOutputTokens: resolution.Client.MaxOutputTokens,
                maxToolRounds: maxRounds,
                loggerFactory: loggerFactory,
                services: serviceProvider,
                timeProvider: clock,
                ct: ct);

            var completedAtUtc = clock.GetUtcNow().UtcDateTime;
            record.Status = AgentOpsDigestStatus.Succeeded;
            record.ReportMarkdown = result.ReportMarkdown;
            record.StageSummaryJson = JsonSerializer.Serialize(result.Stages, StorageJsonOptions);
            record.InputTokens = result.TotalInputTokens;
            record.OutputTokens = result.TotalOutputTokens;
            record.DurationMs = result.TotalDurationMs;
            record.ErrorCode = null;
            record.ErrorMessage = null;
            record.CompletedAtUtc = completedAtUtc;

            await StageMonitoringNotificationsAsync(record, completedAtUtc, ct);
            await db.SaveChangesAsync(ct);

            return MapDetail(record);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            LogDigestFailed(loggerFactory.CreateLogger<AgentOpsDigestService>(), ex, digestId);
            return await MarkFailedAsync(
                record,
                "AGENT_UPSTREAM_ERROR",
                "多阶段运维巡检工作流执行失败，请检查模型配置后重试",
                durationMs: 0,
                ct);
        }
    }

    private async Task<AgentOpsDigestDetailDto> MarkFailedAsync(
        AgentOpsDigestRecord record,
        string errorCode,
        string errorMessage,
        long durationMs,
        CancellationToken ct)
    {
        record.Status = AgentOpsDigestStatus.Failed;
        record.ErrorCode = errorCode;
        record.ErrorMessage = errorMessage;
        record.DurationMs = durationMs;
        record.CompletedAtUtc = clock.GetUtcNow().UtcDateTime;

        await db.SaveChangesAsync(ct);
        return MapDetail(record);
    }

    private async Task StageMonitoringNotificationsAsync(
        AgentOpsDigestRecord record,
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

        var eventKey = $"agent-ops-digest-{record.Id:N}";
        var alreadyNotified = await inbox.GetRecipientsAsync(eventKey, ct);
        var message = new NotificationMessage(
            "agent.ops_digest.completed",
            new Dictionary<string, string>
            {
                ["title"] = record.Title
            });

        var linkUrl = $"/agents/digests?digestId={record.Id:D}";
        foreach (var recipientId in recipients.Except(alreadyNotified))
        {
            inbox.Stage(new StageNotificationCommand(recipientId, string.Empty, message, linkUrl, eventKey, completedAtUtc));
        }
    }

    private List<AITool> BuildReadOnlyDigestTools(CancellationToken ct)
    {
        [Description("Get live operational overview metrics, DB/storage probes, API 5xx/P95, and job queue backlog.")]
        async Task<string> GetOperationalOverview() =>
            JsonSerializer.Serialize(await monitoring.GetOverviewAsync(ct), StorageJsonOptions);

        [Description("List recent active or acknowledged alerts.")]
        async Task<string> ListOpenAlerts() =>
            JsonSerializer.Serialize(
                await monitoring.ListAlertsAsync(new AlertListQuery(Page: 1, PageSize: 20), ct),
                StorageJsonOptions);

        [Description("List recent failed background jobs (up to 15).")]
        async Task<string> ListFailedJobs()
        {
            var rows = await db.Jobs.AsNoTracking()
                .Where(j => j.Status == BackgroundJobStatus.Failed)
                .OrderByDescending(j => j.CreatedAtUtc)
                .Take(15)
                .Select(j => new { j.Id, j.JobType, j.Status, j.ErrorMessage, j.CreatedAtUtc })
                .ToListAsync(ct);
            var sanitized = rows.Select(j => new
            {
                j.Id,
                j.JobType,
                j.Status,
                ErrorSummary = SafeErrorSummary.SanitizeNullable(j.ErrorMessage, SafeErrorSummary.GenericJobExecutionFailure),
                j.CreatedAtUtc
            });
            return JsonSerializer.Serialize(sanitized, StorageJsonOptions);
        }

        [Description("List recent denied or failed operation logs in the last 24 hours (up to 15).")]
        async Task<string> ListAbnormalAuditEvents()
        {
            if (opsLogReader is null)
            {
                return "[]";
            }

            var since = clock.GetUtcNow().UtcDateTime.AddHours(-24);
            var rows = await opsLogReader.QueryRecentOperationLogsAsync(
                since, traceId: null, actionSubstring: null, onlyAbnormal: true, limit: 15, ct);
            return JsonSerializer.Serialize(rows, StorageJsonOptions);
        }

        return
        [
            AIFunctionFactory.Create(GetOperationalOverview, name: "get_operational_overview"),
            AIFunctionFactory.Create(ListOpenAlerts, name: "list_open_alerts"),
            AIFunctionFactory.Create(ListFailedJobs, name: "list_failed_jobs"),
            AIFunctionFactory.Create(ListAbnormalAuditEvents, name: "list_abnormal_audit_events")
        ];
    }

    private static AgentOpsDigestSummaryDto MapSummary(AgentOpsDigestRecord r) => new(
        Id: r.Id,
        TriggerSource: r.TriggerSource,
        TriggeredByName: r.TriggeredByName,
        Status: r.Status,
        Title: r.Title,
        ProviderNameSnapshot: r.ProviderNameSnapshot,
        ModelSnapshot: r.ModelSnapshot,
        InputTokens: r.InputTokens,
        OutputTokens: r.OutputTokens,
        DurationMs: r.DurationMs,
        ErrorCode: r.ErrorCode,
        CreatedAtUtc: r.CreatedAtUtc,
        CompletedAtUtc: r.CompletedAtUtc);

    private static AgentOpsDigestDetailDto MapDetail(AgentOpsDigestRecord r)
    {
        var stages = string.IsNullOrWhiteSpace(r.StageSummaryJson)
            ? []
            : JsonSerializer.Deserialize<List<AgentOpsDigestStageDto>>(r.StageSummaryJson, StorageJsonOptions) ?? [];

        return new AgentOpsDigestDetailDto(
            Id: r.Id,
            TriggerSource: r.TriggerSource,
            TriggeredByName: r.TriggeredByName,
            Status: r.Status,
            Title: r.Title,
            ProviderNameSnapshot: r.ProviderNameSnapshot,
            ModelSnapshot: r.ModelSnapshot,
            ReportMarkdown: r.ReportMarkdown,
            Stages: stages,
            ErrorCode: r.ErrorCode,
            ErrorMessage: r.ErrorMessage,
            InputTokens: r.InputTokens,
            OutputTokens: r.OutputTokens,
            DurationMs: r.DurationMs,
            TraceId: r.TraceId,
            CreatedAtUtc: r.CreatedAtUtc,
            CompletedAtUtc: r.CompletedAtUtc);
    }

    private sealed class SystemDigestUserContext(string traceId) : IAgentUserContext
    {
        private static readonly HashSet<string> ReadOnlyPerms = new(StringComparer.Ordinal)
        {
            MonitoringModule.Read,
            "logging.read"
        };

        public Guid UserId => Guid.Empty;
        public string UserName => "system-ops-digest";
        public string DisplayName => "System Ops Digest Workflow";
        public string TenantId => "default";
        public Guid? DepartmentId => null;
        public string TraceId => traceId;
        public IReadOnlySet<string> Permissions => ReadOnlyPerms;
        public bool HasPermission(string permissionCode) => ReadOnlyPerms.Contains(permissionCode);
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Background ops digest workflow {DigestId} failed")]
    private static partial void LogDigestFailed(ILogger logger, Exception ex, Guid digestId);
}

public sealed class AgentOpsDigestJob(AgentOpsDigestService digestService)
{
    public Task ExecuteAsync(Guid digestId, CancellationToken ct) =>
        digestService.ExecuteDigestAsync(digestId, ct);
}

internal sealed class AgentDailyHealthDigestRecurringHandler(AgentOpsDigestService digestService)
    : IRecurringTaskHandler
{
    public RecurringTaskTemplateDescriptor Descriptor { get; } = new(
        TemplateKey: AgentOpsDigestService.TemplateKey,
        DisplayName: "AI 运维健康巡检日报",
        Description: "通过 3 阶段顺序只读多 Agent 工作流（采集 -> 研判 -> 审校）生成每日健康与异常审计报告，并推送站内通知。",
        DefaultCron: "0 8 * * *",
        DefaultPayloadJson: "{}",
        OwnerModuleKey: AgentsModule.ModuleKey,
        IsBuiltInDefault: false,
        DefaultTaskKey: "agent-daily-health-digest",
        DefaultTaskName: "AI 运维健康巡检日报");

    public async Task ExecuteAsync(RecurringTaskExecutionContext context, CancellationToken ct)
    {
        var traceId = $"recurring-digest-{context.TaskId:N}";
        var digestId = await digestService.EnqueueScheduledAsync(traceId, ct);
        if (digestId.HasValue)
        {
            await digestService.ExecuteDigestAsync(digestId.Value, ct);
        }
    }
}
