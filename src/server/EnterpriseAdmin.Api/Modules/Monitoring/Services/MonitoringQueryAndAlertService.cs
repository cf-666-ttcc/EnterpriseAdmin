using System.Globalization;
using System.Reflection;
using EnterpriseAdmin.Api.Common.Configuration;
using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Common.Identity;
using EnterpriseAdmin.Api.Common.Models;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Audit.Contracts;
using EnterpriseAdmin.Api.Modules.Audit.Services;
using EnterpriseAdmin.Api.Modules.Jobs.Configuration;
using EnterpriseAdmin.Api.Modules.Jobs.Services;
using EnterpriseAdmin.Api.Modules.Monitoring.Dtos;
using EnterpriseAdmin.Api.Modules.Monitoring.Entities;
using EnterpriseAdmin.Api.Modules.System.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;

namespace EnterpriseAdmin.Api.Modules.Monitoring.Services;

public sealed class MonitoringQueryAndAlertService(
    AppDbContext db,
    HealthCheckService healthChecks,
    MonitoringSnapshotStore snapshotStore,
    MonitoringSamplerService sampler,
    ISystemSettingsReader settings,
    IAuditWriter auditWriter,
    IUserDirectoryReader userDirectory,
    IOptions<ObservabilityOptions> observabilityOptions,
    IOptions<StorageOptions> storageOptions,
    IOptions<HangfireOptions> hangfireOptions,
    IHostEnvironment hostEnvironment,
    TimeProvider clock,
    IFileStorage? fileStorage = null)
{
    private const string AuditLinkedHint =
        "已关联 F11 审计与追踪记录；具 audit.read 权限的账号可直接打开同对象审计详情。";

    private const string AuditUnrecordedHint =
        "当前告警尚未关联到可追踪的 F11 审计事件（可能为历史遗留记录），仅保留类型化关联标识。";

    private const string InAppLimitationNote =
        "本页运行于 API 进程内部；若整套 API 停机或不可达，站内页面本身无法自观测，需结合独立外部探针覆盖。";

    private const string LeaseExpiredNote =
        "当前后台任务基于 Hangfire 托管执行锁，IMonitoringApi 未单独暴露租约过期计数；正常执行中的长任务保持 Processing 状态，不误标为卡死。";

    public async Task<OperationalOverviewDto> GetOverviewAsync(CancellationToken ct)
    {
        var nowUtc = clock.GetUtcNow().UtcDateTime;
        var liveReport = await healthChecks.CheckHealthAsync(
            reg => reg.Tags.Contains("live"),
            ct);

        var (staleAfterSeconds, httpWindowSeconds, lowTrafficMinSamples) = await ResolveOverviewSettingsAsync(ct);
        var snap = snapshotStore.GetSnapshot();

        var version = Assembly.GetEntryAssembly()?.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            ?? Assembly.GetExecutingAssembly().GetName().Version?.ToString()
            ?? "unknown";

        var serviceDto = new ServiceLivenessDto(
            ServiceName: string.IsNullOrWhiteSpace(observabilityOptions.Value.ServiceName)
                ? "EnterpriseAdmin.Api"
                : observabilityOptions.Value.ServiceName.Trim(),
            Version: version,
            Edition: ModuleCatalog.Edition,
            Environment: hostEnvironment.EnvironmentName,
            ProcessId: Environment.ProcessId,
            StartedAtUtc: snapshotStore.ProcessStartedAtUtc,
            UptimeSeconds: Math.Max(0, (long)(nowUtc - snapshotStore.ProcessStartedAtUtc).TotalSeconds),
            LiveStatus: liveReport.Status.ToString(),
            DataSource: "in-process:/health/live",
            InAppLimitationNote: InAppLimitationNote);

        // Database probe view (NEVER replace LastSuccessAtUtc with nowUtc!)
        var dbStatus = snap.Database.ResolveStatus(nowUtc, staleAfterSeconds);
        var dbIsStale = snap.Database.IsStale(nowUtc, staleAfterSeconds) || (!snap.Database.LastAttemptSucceeded && snap.Database.LastSuccessAtUtc.HasValue);
        var dbDto = new DependencyProbeDto(
            Status: dbStatus.ToString(),
            Ready: snap.Database.LastAttemptSucceeded
                ? snap.Database.LastSuccessValue?.Ready
                : snap.Database.LastAttemptAtUtc.HasValue ? false : null,
            DurationMs: snap.Database.LastSuccessValue?.DurationMs,
            DataSource: MonitoringSamplerService.DataSourceDatabase,
            LastSuccessAtUtc: snap.Database.LastSuccessAtUtc,
            LastAttemptAtUtc: snap.Database.LastAttemptAtUtc,
            IsStale: dbIsStale,
            ErrorSummary: snap.Database.LastErrorSummary,
            PendingOutageStartedAtUtc: snap.PendingDbOutage?.StartedAtUtc);

        // File storage probe view
        var fsStatus = snap.FileStorage.ResolveStatus(nowUtc, staleAfterSeconds);
        var fsIsStale = snap.FileStorage.IsStale(nowUtc, staleAfterSeconds) || (!snap.FileStorage.LastAttemptSucceeded && snap.FileStorage.LastSuccessAtUtc.HasValue);
        var fsVal = snap.FileStorage.LastSuccessValue;
        var fsDto = new FileStorageSignalDto(
            Status: fsStatus.ToString(),
            Enabled: fsVal?.Enabled ?? (fileStorage is not null),
            Ready: fsVal?.Ready,
            Provider: fsVal?.Provider ?? storageOptions.Value.Provider,
            MinFreeSpaceMb: fsVal?.MinFreeSpaceMb ?? storageOptions.Value.MinFreeSpaceMb,
            AvailableFreeSpaceBytes: fsVal?.AvailableFreeSpaceBytes,
            ProbeDurationMs: fsVal?.ProbeDurationMs,
            AggregateStatsAvailable: fsVal?.AggregateStatsAvailable ?? false,
            AggregateStats: fsVal?.AggregateStats,
            AggregateStatsNote: fsVal?.AggregateStatsNote,
            DataSource: MonitoringSamplerService.DataSourceFileStorage,
            LastSuccessAtUtc: snap.FileStorage.LastSuccessAtUtc,
            LastAttemptAtUtc: snap.FileStorage.LastAttemptAtUtc,
            IsStale: fsIsStale,
            ErrorSummary: snap.FileStorage.LastErrorSummary);

        // API performance view (explicitly separating 5xx availability from 4xx diagnostic counts)
        var apiVal = snap.ApiPerformance.LastSuccessValue;
        var isNoTraffic = apiVal is not null && apiVal.TotalRequests == 0;
        var apiStatus = snap.ApiPerformance.ResolveStatus(nowUtc, staleAfterSeconds, isNoTraffic);
        var apiIsStale = snap.ApiPerformance.IsStale(nowUtc, staleAfterSeconds) || (!snap.ApiPerformance.LastAttemptSucceeded && snap.ApiPerformance.LastSuccessAtUtc.HasValue);
        var effectiveMinSamples = apiVal?.LowTrafficMinSamples ?? lowTrafficMinSamples;
        var apiDto = new ApiPerformanceSignalDto(
            Status: apiStatus.ToString(),
            WindowSeconds: apiVal?.WindowSeconds ?? httpWindowSeconds,
            LowTrafficMinSamples: effectiveMinSamples,
            IsLowTraffic: apiVal is not null && apiVal.TotalRequests > 0 && apiVal.TotalRequests < effectiveMinSamples,
            AvailabilityStatusRange: "HTTP 500-599（服务端故障）",
            DiagnosticStatusRange: "HTTP 400-499（权限拒绝 / 参数校验，仅作诊断统计，不自动等同服务故障）",
            TotalRequests: apiVal?.TotalRequests,
            ServerErrorCount: apiVal?.ServerErrorCount,
            ServerErrorRatePercent: apiVal?.ServerErrorRatePercent,
            P95LatencyMs: apiVal?.P95LatencyMs,
            ClientErrorCount: apiVal?.ClientErrorCount,
            AuthDeniedCount: apiVal?.AuthDeniedCount,
            ValidationAndOther4xxCount: apiVal?.ValidationAndOther4xxCount,
            LastRequestRecordedAtUtc: apiVal?.LastRequestRecordedAtUtc,
            TopRoutes: apiVal?.TopRoutes ?? [],
            DataSource: MonitoringSamplerService.DataSourceApiWindow,
            LastSuccessAtUtc: snap.ApiPerformance.LastSuccessAtUtc,
            LastAttemptAtUtc: snap.ApiPerformance.LastAttemptAtUtc,
            IsStale: apiIsStale,
            ErrorSummary: snap.ApiPerformance.LastErrorSummary);

        // Background worker & queue view
        var bgStatus = snap.BackgroundProcessing.ResolveStatus(nowUtc, staleAfterSeconds);
        var bgIsStale = snap.BackgroundProcessing.IsStale(nowUtc, staleAfterSeconds) || (!snap.BackgroundProcessing.LastAttemptSucceeded && snap.BackgroundProcessing.LastSuccessAtUtc.HasValue);
        var bgVal = snap.BackgroundProcessing.LastSuccessValue;
        var bgDto = new BackgroundProcessingSignalDto(
            Status: bgStatus.ToString(),
            HangfireServerEnabled: bgVal?.HangfireServerEnabled ?? hangfireOptions.Value.EnableServer,
            WorkerState: bgVal?.WorkerState ?? (snap.BackgroundProcessing.LastAttemptAtUtc.HasValue && !snap.BackgroundProcessing.LastAttemptSucceeded ? "Unavailable" : "NotCollected"),
            ActiveServerCount: bgVal?.ActiveServerCount,
            TotalWorkers: bgVal?.TotalWorkers,
            LatestServerHeartbeatUtc: bgVal?.LatestServerHeartbeatUtc,
            PendingTotalCount: bgVal?.PendingTotalCount,
            ExecutableNowCount: bgVal?.ExecutableNowCount,
            WaitingRetryBackoffCount: bgVal?.WaitingRetryBackoffCount,
            ProcessingCount: bgVal?.ProcessingCount,
            FailedJobCount: bgVal?.FailedJobCount,
            LeaseExpiredAvailable: false,
            LeaseExpiredCount: null,
            LeaseExpiredNote: LeaseExpiredNote,
            AppJobStatsAvailable: bgVal?.AppJobStatsAvailable ?? false,
            AppJobsPendingCount: bgVal?.AppJobsPendingCount,
            AppJobsRunningCount: bgVal?.AppJobsRunningCount,
            AppJobsSucceededLast24hCount: bgVal?.AppJobsSucceededLast24hCount,
            AppJobsFailedLast24hCount: bgVal?.AppJobsFailedLast24hCount,
            OldestPendingAppJobAgeSeconds: bgVal?.OldestPendingAppJobAgeSeconds,
            RecurringTaskCount: bgVal?.RecurringTaskCount,
            EnabledRecurringTaskCount: bgVal?.EnabledRecurringTaskCount,
            AppJobsByType: bgVal?.AppJobsByType ?? [],
            AppJobStatsNote: bgVal?.AppJobStatsNote,
            DataSource: MonitoringSamplerService.DataSourceBackgroundQueue,
            LastSuccessAtUtc: snap.BackgroundProcessing.LastSuccessAtUtc,
            LastAttemptAtUtc: snap.BackgroundProcessing.LastAttemptAtUtc,
            IsStale: bgIsStale,
            ErrorSummary: snap.BackgroundProcessing.LastErrorSummary);

        // Unconfigured external sources (honest disclosure, zero fake charts or zero values)
        var otlpConfigured = !string.IsNullOrWhiteSpace(observabilityOptions.Value.OtlpEndpoint);
        var externalDto = new ExternalSourcesSummaryDto(
            HistoryQueryConfigured: false,
            HistoryQueryStatus: SignalSampleStatus.NotConfigured.ToString(),
            HistoryQueryNote: otlpConfigured
                ? "已配置 OTLP 外发导出端点，但站内未接入可查询的外部历史时序库；当前仅展示进程内实时快照与最近采样结果，不绘制模拟趋势。"
                : "未配置外部历史指标查询数据源；当前仅展示进程内实时快照与最近采样结果，不绘制模拟趋势。",
            OtlpExportConfigured: otlpConfigured,
            HostMetricsStatus: SignalSampleStatus.NotConfigured.ToString(),
            HostMetricsNote: "未接入主机资源（CPU / 内存 / 磁盘 IOPS）采集源，不以零值替代。",
            DbResourceMetricsStatus: SignalSampleStatus.NotConfigured.ToString(),
            DbResourceMetricsNote: "未接入数据库资源明细（连接池 / 慢查询耗时）采集源，不以零值替代。");

        // Alert summary (degrades gracefully if DB is temporarily unavailable)
        var alertSummary = await QueryAlertSummarySafeAsync(ct);

        return new OperationalOverviewDto(
            GeneratedAtUtc: nowUtc,
            SampleStaleThresholdSeconds: staleAfterSeconds,
            HttpWindowSeconds: httpWindowSeconds,
            LowTrafficMinSamples: lowTrafficMinSamples,
            Service: serviceDto,
            Database: dbDto,
            FileStorage: fsDto,
            ApiPerformance: apiDto,
            BackgroundProcessing: bgDto,
            ExternalSources: externalDto,
            AlertSummary: alertSummary);
    }

    public async Task<OperationalOverviewDto> TriggerSampleAndGetOverviewAsync(string traceId, CancellationToken ct)
    {
        await sampler.SampleAndEvaluateAsync(ct, traceId);
        return await GetOverviewAsync(ct);
    }

    public async Task<PagedResult<AlertIncidentDto>> ListAlertsAsync(AlertListQuery filter, CancellationToken ct)
    {
        await sampler.EnsureDefaultRulesExistAsync(clock.GetUtcNow().UtcDateTime, ct);

        var (p, ps) = PaginationHelper.Normalize(filter.Page, filter.PageSize);
        var query = db.AlertIncidents
            .AsNoTracking()
            .Include(i => i.Rule)
            .AsQueryable();

        if (!string.IsNullOrWhiteSpace(filter.Status)
            && Enum.TryParse<AlertIncidentStatus>(filter.Status.Trim(), ignoreCase: true, out var parsedStatus))
        {
            query = query.Where(i => i.Status == parsedStatus);
        }

        if (!string.IsNullOrWhiteSpace(filter.Severity))
        {
            var sev = filter.Severity.Trim();
            query = query.Where(i => i.Severity == sev);
        }

        if (!string.IsNullOrWhiteSpace(filter.RuleKey))
        {
            var rk = filter.RuleKey.Trim();
            query = query.Where(i => i.RuleKey == rk);
        }

        if (!string.IsNullOrWhiteSpace(filter.Scope))
        {
            var sc = filter.Scope.Trim();
            query = query.Where(i => i.Scope == sc);
        }

        if (!string.IsNullOrWhiteSpace(filter.Keyword))
        {
            var kw = filter.Keyword.Trim();
            query = query.Where(i => i.RuleName.Contains(kw)
                || i.RuleKey.Contains(kw)
                || i.Scope.Contains(kw)
                || i.TriggerReason.Contains(kw));
        }

        var ordered = query
            .OrderBy(i => i.Status == AlertIncidentStatus.Resolved ? 1 : 0)
            .ThenByDescending(i => i.TriggeredAtUtc)
            .ThenByDescending(i => i.Id);

        var total = await ordered.CountAsync(ct);
        var rows = await ordered
            .Skip((p - 1) * ps)
            .Take(ps)
            .ToListAsync(ct);

        var items = rows.Select(MapIncidentSummary).ToList();
        return new PagedResult<AlertIncidentDto>(items, p, ps, total);
    }

    public async Task<AlertIncidentDetailDto> GetAlertDetailAsync(Guid id, CancellationToken ct)
    {
        var incident = await db.AlertIncidents
            .AsNoTracking()
            .Include(i => i.Rule)
            .FirstOrDefaultAsync(i => i.Id == id, ct)
            ?? throw ApiException.NotFound("ALERT_INCIDENT_NOT_FOUND", "告警事件不存在");

        return await MapIncidentDetailAsync(incident, ct);
    }

    public async Task<AlertIncidentDetailDto> AcknowledgeAlertAsync(
        AcknowledgeAlertCommand command,
        CancellationToken ct)
    {
        var id = command.AlertId;
        var request = command.Request;
        var actorId = command.ActorId;
        var traceId = command.TraceId;
        var note = request.Note?.Trim();
        if (note is { Length: > 500 })
        {
            throw ApiException.BadRequest("VALIDATION_ERROR", "确认备注不能超过 500 个字符",
                new Dictionary<string, string[]> { ["note"] = ["确认备注不能超过 500 个字符"] });
        }

        var incident = await db.AlertIncidents
            .Include(i => i.Rule)
            .FirstOrDefaultAsync(i => i.Id == id, ct)
            ?? throw ApiException.NotFound("ALERT_INCIDENT_NOT_FOUND", "告警事件不存在");

        incident.CheckVersion(request.RowVersion);

        if (incident.Status == AlertIncidentStatus.Resolved)
        {
            throw ApiException.Conflict("ALERT_ALREADY_RESOLVED", "该告警事件已恢复，无需再次确认");
        }

        var actorName = await ResolveActorNameAsync(actorId, ct);
        var nowUtc = clock.GetUtcNow().UtcDateTime;

        // Confirmation records operator and timestamp without altering the actual metric condition or marking Resolved.
        if (incident.Status == AlertIncidentStatus.Active)
        {
            incident.Status = AlertIncidentStatus.Acknowledged;
            incident.AcknowledgedById = actorId;
            incident.AcknowledgedByName = actorName;
            incident.AcknowledgedAtUtc = nowUtc;
            incident.AcknowledgeNote = string.IsNullOrWhiteSpace(note) ? null : note;
        }
        else if (!string.IsNullOrWhiteSpace(note))
        {
            // Preserve original operator/timestamp if already acknowledged; allow updating note only when provided.
            incident.AcknowledgeNote = note;
        }

        incident.UpdatedAtUtc = nowUtc;

        auditWriter.Stage(
            new global::EnterpriseAdmin.Api.Modules.Audit.Contracts.AuditEventCommand(
                actorId,
                actorName,
                "alerts.acknowledge",
                "AlertIncident",
                incident.Id.ToString(),
                "Success",
                traceId,
                new Dictionary<string, object?>
                {
                    ["alertIncidentId"] = incident.Id,
                    ["alertRuleKey"] = incident.RuleKey,
                    ["alertScope"] = incident.Scope,
                    ["alertStatus"] = incident.Status.ToString()
                }
            )
        );

        await db.SaveChangesAsync(ct);
        return await MapIncidentDetailAsync(incident, ct);
    }

    public async Task<IReadOnlyList<AlertRuleDto>> ListRulesAsync(CancellationToken ct)
    {
        await sampler.EnsureDefaultRulesExistAsync(clock.GetUtcNow().UtcDateTime, ct);

        var rules = await db.AlertRules
            .AsNoTracking()
            .OrderBy(r => r.RuleKey)
            .ToListAsync(ct);

        return rules.Select(MapRule).ToList();
    }

    public async Task<AlertRuleDto> UpdateRuleAsync(
        UpdateAlertRuleCommand command,
        CancellationToken ct)
    {
        var id = command.RuleId;
        var request = command.Request;
        var actorId = command.ActorId;
        var traceId = command.TraceId;
        var rule = await db.AlertRules
            .FirstOrDefaultAsync(r => r.Id == id, ct)
            ?? throw ApiException.NotFound("ALERT_RULE_NOT_FOUND", "告警规则不存在");

        rule.CheckVersion(request.RowVersion);

        var errors = new Dictionary<string, string[]>();

        if (request.Threshold.HasValue)
        {
            if (rule.MetricKey is DefaultAlertRuleCatalog.MetricDatabaseReady or DefaultAlertRuleCatalog.MetricFileStorageReady)
            {
                if (request.Threshold.Value != 0m && request.Threshold.Value != 1m)
                {
                    errors["threshold"] = ["就绪类指标阈值仅允许设置为 0（未就绪）或 1（就绪）"];
                }
            }
            else if (rule.Unit == "%" && (request.Threshold.Value < 0m || request.Threshold.Value > 100m))
            {
                errors["threshold"] = ["百分比阈值必须在 0 到 100 之间"];
            }
            else if (request.Threshold.Value < 0m || request.Threshold.Value > 1_000_000m)
            {
                errors["threshold"] = ["阈值必须在 0 到 1000000 之间"];
            }
        }

        if (request.ConsecutiveBreachesRequired.HasValue && request.ConsecutiveBreachesRequired.Value is < 1 or > 20)
        {
            errors["consecutiveBreachesRequired"] = ["连续触发次数必须在 1 到 20 之间"];
        }

        if (request.ObservationWindowSeconds.HasValue && request.ObservationWindowSeconds.Value is < 60 or > 900)
        {
            errors["observationWindowSeconds"] = ["观察窗口必须在 60 到 900 秒之间"];
        }

        if (request.MinSampleCount.HasValue && request.MinSampleCount.Value is < 0 or > 100_000)
        {
            errors["minSampleCount"] = ["最小样本量必须在 0 到 100000 之间"];
        }

        if (request.Severity is not null && !AlertSeverities.All.Contains(request.Severity.Trim()))
        {
            errors["severity"] = ["告警级别仅支持 Critical、Warning 或 Info"];
        }

        if (errors.Count > 0)
        {
            throw ApiException.BadRequest("VALIDATION_ERROR", "告警规则参数不合法", errors);
        }

        if (request.Threshold.HasValue) rule.Threshold = request.Threshold.Value;
        if (request.ConsecutiveBreachesRequired.HasValue) rule.ConsecutiveBreachesRequired = request.ConsecutiveBreachesRequired.Value;
        if (request.ObservationWindowSeconds.HasValue) rule.ObservationWindowSeconds = request.ObservationWindowSeconds.Value;
        if (request.MinSampleCount.HasValue) rule.MinSampleCount = request.MinSampleCount.Value;
        if (request.Severity is not null) rule.Severity = request.Severity.Trim();
        if (request.IsEnabled.HasValue)
        {
            // Disabling a rule MUST NOT resolve existing open incidents; only pauses new evaluation.
            rule.IsEnabled = request.IsEnabled.Value;
            if (!rule.IsEnabled)
            {
                rule.ConsecutiveBreachCount = 0;
            }
        }
        if (request.IsThresholdConfirmed.HasValue) rule.IsThresholdConfirmed = request.IsThresholdConfirmed.Value;

        var nowUtc = clock.GetUtcNow().UtcDateTime;
        rule.UpdatedAtUtc = nowUtc;
        rule.UpdatedById = actorId;

        var actorName = await ResolveActorNameAsync(actorId, ct);
        auditWriter.Stage(
            new global::EnterpriseAdmin.Api.Modules.Audit.Contracts.AuditEventCommand(
                actorId,
                actorName,
                "alert_rules.update",
                "AlertRule",
                rule.Id.ToString(),
                "Success",
                traceId,
                new Dictionary<string, object?>
                {
                    ["alertRuleKey"] = rule.RuleKey,
                    ["alertScope"] = rule.Scope,
                    ["alertRuleEnabled"] = rule.IsEnabled,
                    ["alertThreshold"] = rule.Threshold.ToString(CultureInfo.InvariantCulture)
                }
            )
        );

        await db.SaveChangesAsync(ct);
        return MapRule(rule);
    }

    private async Task<(int StaleSeconds, int HttpWindowSeconds, int LowTrafficMinSamples)> ResolveOverviewSettingsAsync(CancellationToken ct)
    {
        var defaultStale = 180;
        var defaultWindow = 300;
        var defaultMinSamples = 20;

        try
        {
            var staleRaw = await settings.GetValueAsync(MonitoringModule.SettingSampleStaleSeconds, ct);
            var winRaw = await settings.GetValueAsync(MonitoringModule.SettingHttpWindowSeconds, ct);
            var minRaw = await settings.GetValueAsync(MonitoringModule.SettingLowTrafficMinSamples, ct);
            return (
                int.Parse(staleRaw, CultureInfo.InvariantCulture),
                int.Parse(winRaw, CultureInfo.InvariantCulture),
                int.Parse(minRaw, CultureInfo.InvariantCulture));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return (defaultStale, defaultWindow, defaultMinSamples);
        }
    }

    private async Task<AlertSummaryDto> QueryAlertSummarySafeAsync(CancellationToken ct)
    {
        try
        {
            var activeCount = await db.AlertIncidents.AsNoTracking().CountAsync(i => i.Status == AlertIncidentStatus.Active, ct);
            var acknowledgedCount = await db.AlertIncidents.AsNoTracking().CountAsync(i => i.Status == AlertIncidentStatus.Acknowledged, ct);
            var totalRules = await db.AlertRules.AsNoTracking().CountAsync(ct);
            var enabledRules = await db.AlertRules.AsNoTracking().CountAsync(r => r.IsEnabled, ct);

            return new AlertSummaryDto(
                DataAvailable: true,
                ActiveCount: activeCount,
                AcknowledgedCount: acknowledgedCount,
                EnabledRuleCount: enabledRules,
                TotalRuleCount: totalRules,
                ErrorSummary: null);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return new AlertSummaryDto(
                DataAvailable: false,
                ActiveCount: null,
                AcknowledgedCount: null,
                EnabledRuleCount: null,
                TotalRuleCount: null,
                ErrorSummary: $"告警摘要读取失败（数据库可能暂不可用）：{ex.GetType().Name}");
        }
    }

    private Task<string> ResolveActorNameAsync(Guid actorId, CancellationToken ct) =>
        userDirectory.GetDisplayNameAsync(actorId, ct);

    private static AlertIncidentDto MapIncidentSummary(AlertIncident i) => new(
        Id: i.Id,
        RuleId: i.RuleId,
        RuleKey: i.RuleKey,
        RuleName: i.RuleName,
        Scope: i.Scope,
        MetricKey: i.MetricKey,
        Unit: i.Unit,
        Severity: i.Severity,
        Status: i.Status.ToString(),
        DataSource: i.DataSource,
        TriggeredAtUtc: i.TriggeredAtUtc,
        TriggerReason: i.TriggerReason,
        TriggerValue: i.TriggerValue,
        ThresholdSnapshot: i.ThresholdSnapshot,
        ComparisonOperatorSnapshot: i.ComparisonOperatorSnapshot,
        LastSampleAtUtc: i.LastSampleAtUtc,
        LastObservedAtUtc: i.LastObservedAtUtc,
        LastObservedValue: i.LastObservedValue,
        SampleCount: i.SampleCount,
        AcknowledgedByName: i.AcknowledgedByName,
        AcknowledgedAtUtc: i.AcknowledgedAtUtc,
        ResolvedAtUtc: i.ResolvedAtUtc,
        RuleCurrentlyEnabled: i.Rule?.IsEnabled ?? false,
        RowVersion: i.RowVersion.ToString("D"));

    private async Task<AlertIncidentDetailDto> MapIncidentDetailAsync(AlertIncident i, CancellationToken ct)
    {
        var ruleEnabled = i.Rule?.IsEnabled ?? false;
        string? pausedReason = null;
        if (i.Status != AlertIncidentStatus.Resolved && !ruleEnabled)
        {
            pausedReason = "关联规则当前已停用；评估已暂停，但在重新启用并采到证明恢复的有效样本前，该告警不会自动标记为已恢复。";
        }

        var correlation = await ResolveAuditCorrelationAsync(i, ct);

        return new AlertIncidentDetailDto(
            Id: i.Id,
            RuleId: i.RuleId,
            RuleKey: i.RuleKey,
            RuleName: i.RuleName,
            Scope: i.Scope,
            MetricKey: i.MetricKey,
            Unit: i.Unit,
            Severity: i.Severity,
            Status: i.Status.ToString(),
            DataSource: i.DataSource,
            TriggeredAtUtc: i.TriggeredAtUtc,
            TriggerReason: i.TriggerReason,
            TriggerValue: i.TriggerValue,
            ThresholdSnapshot: i.ThresholdSnapshot,
            ComparisonOperatorSnapshot: i.ComparisonOperatorSnapshot,
            LastSampleAtUtc: i.LastSampleAtUtc,
            LastObservedAtUtc: i.LastObservedAtUtc,
            LastObservedValue: i.LastObservedValue,
            SampleCount: i.SampleCount,
            AcknowledgedById: i.AcknowledgedById,
            AcknowledgedByName: i.AcknowledgedByName,
            AcknowledgedAtUtc: i.AcknowledgedAtUtc,
            AcknowledgeNote: i.AcknowledgeNote,
            ResolvedAtUtc: i.ResolvedAtUtc,
            ResolvedReason: i.ResolvedReason,
            RuleCurrentlyEnabled: ruleEnabled,
            EvaluationPausedReason: pausedReason,
            RelatedJobType: i.RelatedJobType,
            AuditCorrelation: correlation,
            RowVersion: i.RowVersion.ToString("D"));
    }

    private async Task<AuditCorrelationRefDto> ResolveAuditCorrelationAsync(AlertIncident i, CancellationToken ct)
    {
        var resourceType = i.RelatedResourceType ?? "AlertIncident";
        var resourceId = i.RelatedResourceId ?? i.Id.ToString("D");
        var incidentIdText = i.Id.ToString("D");
        var ruleIdText = i.RuleId.ToString("D");

        var incidentEventId = await db.AuditEvents.AsNoTracking()
            .Where(a => a.ResourceType == "AlertIncident" && a.ResourceId == incidentIdText)
            .OrderByDescending(a => a.CreatedAtUtc)
            .ThenByDescending(a => a.Id)
            .Select(a => (Guid?)a.Id)
            .FirstOrDefaultAsync(ct);

        if (incidentEventId.HasValue)
        {
            return new AuditCorrelationRefDto(
                ResourceType: resourceType,
                ResourceId: resourceId,
                TraceId: i.CorrelationTraceId,
                AuditDetailLinkEnabled: true,
                IntegrationHint: AuditLinkedHint,
                AuditRefType: AuditReferenceTypes.AuditEvent,
                AuditRefId: incidentEventId.Value.ToString("D"),
                AuditEventId: incidentEventId.Value);
        }

        if (!string.IsNullOrWhiteSpace(i.CorrelationTraceId))
        {
            var traceEventId = await db.AuditEvents.AsNoTracking()
                .Where(a => a.TraceId == i.CorrelationTraceId)
                .OrderByDescending(a => a.CreatedAtUtc)
                .ThenByDescending(a => a.Id)
                .Select(a => (Guid?)a.Id)
                .FirstOrDefaultAsync(ct);

            if (traceEventId.HasValue)
            {
                return new AuditCorrelationRefDto(
                    ResourceType: resourceType,
                    ResourceId: resourceId,
                    TraceId: i.CorrelationTraceId,
                    AuditDetailLinkEnabled: true,
                    IntegrationHint: AuditLinkedHint,
                    AuditRefType: AuditReferenceTypes.TraceId,
                    AuditRefId: i.CorrelationTraceId,
                    AuditEventId: traceEventId.Value);
            }
        }

        var ruleEventId = await db.AuditEvents.AsNoTracking()
            .Where(a => a.ResourceType == "AlertRule" && a.ResourceId == ruleIdText)
            .OrderByDescending(a => a.CreatedAtUtc)
            .ThenByDescending(a => a.Id)
            .Select(a => (Guid?)a.Id)
            .FirstOrDefaultAsync(ct);

        if (ruleEventId.HasValue)
        {
            return new AuditCorrelationRefDto(
                ResourceType: resourceType,
                ResourceId: resourceId,
                TraceId: i.CorrelationTraceId,
                AuditDetailLinkEnabled: true,
                IntegrationHint: AuditLinkedHint,
                AuditRefType: AuditReferenceTypes.AuditEvent,
                AuditRefId: ruleEventId.Value.ToString("D"),
                AuditEventId: ruleEventId.Value);
        }

        return new AuditCorrelationRefDto(
            ResourceType: resourceType,
            ResourceId: resourceId,
            TraceId: i.CorrelationTraceId,
            AuditDetailLinkEnabled: false,
            IntegrationHint: AuditUnrecordedHint);
    }

    private static AlertRuleDto MapRule(AlertRule r) => new(
        Id: r.Id,
        RuleKey: r.RuleKey,
        Name: r.Name,
        Description: r.Description,
        Scope: r.Scope,
        MetricKey: r.MetricKey,
        ComparisonOperator: r.ComparisonOperator,
        Unit: r.Unit,
        Threshold: r.Threshold,
        ConsecutiveBreachesRequired: r.ConsecutiveBreachesRequired,
        ObservationWindowSeconds: r.ObservationWindowSeconds,
        MinSampleCount: r.MinSampleCount,
        Severity: r.Severity,
        IsEnabled: r.IsEnabled,
        IsThresholdConfirmed: r.IsThresholdConfirmed,
        StatusRangeNote: r.StatusRangeNote,
        ConsecutiveBreachCount: r.ConsecutiveBreachCount,
        LastEvaluatedAtUtc: r.LastEvaluatedAtUtc,
        LastEvaluatedSampleAtUtc: r.LastEvaluatedSampleAtUtc,
        UpdatedAtUtc: r.UpdatedAtUtc,
        RowVersion: r.RowVersion.ToString("D"));
}
