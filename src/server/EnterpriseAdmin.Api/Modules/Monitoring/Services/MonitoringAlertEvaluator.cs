using System.Globalization;
using EnterpriseAdmin.Api.Common.Observability;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Audit.Services;
using EnterpriseAdmin.Api.Modules.Audit.Contracts;
using EnterpriseAdmin.Api.Modules.Monitoring.Entities;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace EnterpriseAdmin.Api.Modules.Monitoring.Services;

public sealed partial class MonitoringAlertEvaluator(
    AppDbContext db,
    MonitoringSnapshotStore snapshotStore,
    RuntimeHttpMetricsStore httpMetricsStore,
    IAuditWriter? auditWriter,
    ILogger<MonitoringAlertEvaluator> logger)
{
    public async Task EvaluateAsync(AlertEvaluationCommand command, CancellationToken ct)
    {
        var sampledAtUtc = command.SampledAtUtc;
        var traceId = command.TraceId;
        try
        {
            await EnsureDefaultRulesExistAsync(sampledAtUtc, ct);

            var rules = await db.AlertRules
                .OrderBy(r => r.RuleKey)
                .ToListAsync(ct);

            var openIncidents = await db.AlertIncidents
                .Where(i => i.Status != AlertIncidentStatus.Resolved)
                .ToListAsync(ct);

            var openByRuleAndScope = openIncidents
                .ToDictionary(i => (i.RuleId, i.Scope));

            var snap = snapshotStore.GetSnapshot();

            // Flush any transient in-process DB outage detected while PostgreSQL was unreachable
            if (snap.Database.LastAttemptSucceeded && snap.Database.LastSuccessValue?.Ready == true)
            {
                var pendingOutage = snapshotStore.ConsumePendingDatabaseOutage();
                if (pendingOutage is not null)
                {
                    var dbRule = rules.FirstOrDefault(r => string.Equals(r.RuleKey, DefaultAlertRuleCatalog.RuleDbReadiness, StringComparison.Ordinal));
                    if (dbRule is not null && dbRule.IsEnabled)
                    {
                        await RecordRecoveredTransientDatabaseOutageAsync(
                            dbRule,
                            pendingOutage,
                            sampledAtUtc,
                            openByRuleAndScope,
                            ct);
                    }
                }
            }

            foreach (var rule in rules)
            {
                // Disabled rules MUST NOT resolve existing open incidents and do not evaluate new samples.
                if (!rule.IsEnabled)
                {
                    continue;
                }

                var evalInput = ExtractEvaluationInput(rule, snap, httpMetricsStore);
                if (!evalInput.CanEvaluate || !evalInput.SampleAtUtc.HasValue || !evalInput.ObservedValue.HasValue)
                {
                    // Missing/failed/stale/no-traffic/low-traffic samples MUST NEVER resolve open incidents.
                    rule.LastEvaluatedAtUtc = sampledAtUtc;
                    continue;
                }

                // Deduplicate repeated evaluation of the exact same sample timestamp
                if (rule.LastEvaluatedSampleAtUtc.HasValue && evalInput.SampleAtUtc.Value <= rule.LastEvaluatedSampleAtUtc.Value)
                {
                    continue;
                }

                rule.LastEvaluatedAtUtc = sampledAtUtc;
                rule.LastEvaluatedSampleAtUtc = evalInput.SampleAtUtc.Value;

                var observed = evalInput.ObservedValue.Value;
                var isBreached = AlertComparisonOperators.IsBreached(rule.ComparisonOperator, observed, rule.Threshold);
                var openKey = (rule.Id, rule.Scope);
                openByRuleAndScope.TryGetValue(openKey, out var existingOpen);

                if (isBreached)
                {
                    rule.ConsecutiveBreachCount++;
                    if (rule.ConsecutiveBreachCount >= Math.Max(1, rule.ConsecutiveBreachesRequired))
                    {
                        if (existingOpen is not null)
                        {
                            existingOpen.LastSampleAtUtc = evalInput.SampleAtUtc.Value;
                            existingOpen.LastObservedAtUtc = sampledAtUtc;
                            existingOpen.LastObservedValue = observed;
                            existingOpen.SampleCount = evalInput.SampleCount;
                            existingOpen.UpdatedAtUtc = sampledAtUtc;
                        }
                        else
                        {
                            var triggerReason = BuildTriggerReason(rule, observed, evalInput.SampleCount);
                            var incident = new AlertIncident
                            {
                                Id = Guid.CreateVersion7(),
                                RuleId = rule.Id,
                                RuleKey = rule.RuleKey,
                                RuleName = rule.Name,
                                Scope = rule.Scope,
                                MetricKey = rule.MetricKey,
                                Unit = rule.Unit,
                                Severity = rule.Severity,
                                Status = AlertIncidentStatus.Active,
                                DataSource = evalInput.DataSource,
                                TriggeredAtUtc = evalInput.SampleAtUtc.Value,
                                TriggerReason = triggerReason,
                                TriggerValue = observed,
                                ThresholdSnapshot = rule.Threshold,
                                ComparisonOperatorSnapshot = rule.ComparisonOperator,
                                LastSampleAtUtc = evalInput.SampleAtUtc.Value,
                                LastObservedAtUtc = sampledAtUtc,
                                LastObservedValue = observed,
                                SampleCount = evalInput.SampleCount,
                                CorrelationTraceId = traceId,
                                RelatedResourceType = "AlertRule",
                                RelatedResourceId = rule.RuleKey,
                                RelatedJobType = null,
                                RowVersion = Guid.NewGuid(),
                                CreatedAtUtc = sampledAtUtc,
                                UpdatedAtUtc = sampledAtUtc
                            };
                            db.AlertIncidents.Add(incident);
                            openByRuleAndScope[openKey] = incident;
                            StageAlertAudit(
                                action: "alerts.triggered",
                                incident: incident,
                                traceId: traceId);
                        }
                    }
                }
                else
                {
                    // Only a NEW valid sample proving the condition returned to normal resolves an open incident.
                    rule.ConsecutiveBreachCount = 0;
                    if (existingOpen is not null)
                    {
                        existingOpen.Status = AlertIncidentStatus.Resolved;
                        existingOpen.ResolvedAtUtc = evalInput.SampleAtUtc.Value;
                        existingOpen.ResolvedReason = BuildResolvedReason(rule, observed, evalInput.SampleCount);
                        existingOpen.LastSampleAtUtc = evalInput.SampleAtUtc.Value;
                        existingOpen.LastObservedAtUtc = sampledAtUtc;
                        existingOpen.LastObservedValue = observed;
                        existingOpen.SampleCount = evalInput.SampleCount;
                        existingOpen.UpdatedAtUtc = sampledAtUtc;
                        openByRuleAndScope.Remove(openKey);
                        StageAlertAudit(
                            action: "alerts.resolved",
                            incident: existingOpen,
                            traceId: traceId);
                    }
                }
            }

            try
            {
                await db.SaveChangesAsync(ct);
            }
            catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
            {
                // Concurrent instance inserted an open incident for the same (RuleId, Scope); safely ignore duplicate creation.
                LogConcurrentIncidentCollision(logger, ex);
                db.ChangeTracker.Clear();
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogEvaluationFailure(logger, ex);
        }
    }

    private async Task RecordRecoveredTransientDatabaseOutageAsync(
        AlertRule dbRule,
        PendingDatabaseOutage outage,
        DateTime recoveredAtUtc,
        Dictionary<(Guid RuleId, string Scope), AlertIncident> openByRuleAndScope,
        CancellationToken ct)
    {
        var key = (dbRule.Id, dbRule.Scope);
        if (openByRuleAndScope.TryGetValue(key, out var existingOpen))
        {
            existingOpen.Status = AlertIncidentStatus.Resolved;
            existingOpen.ResolvedAtUtc = recoveredAtUtc;
            existingOpen.ResolvedReason = "PostgreSQL 就绪探针恢复健康（ready=1）";
            existingOpen.LastSampleAtUtc = recoveredAtUtc;
            existingOpen.LastObservedAtUtc = recoveredAtUtc;
            existingOpen.LastObservedValue = 1m;
            existingOpen.UpdatedAtUtc = recoveredAtUtc;
            openByRuleAndScope.Remove(key);
            StageAlertAudit(
                action: "alerts.resolved",
                incident: existingOpen,
                traceId: outage.TraceId);
            return;
        }

        // Insert a historical resolved outage incident recording observed outage start & recovery times
        var resolvedIncident = new AlertIncident
        {
            Id = Guid.CreateVersion7(),
            RuleId = dbRule.Id,
            RuleKey = dbRule.RuleKey,
            RuleName = dbRule.Name,
            Scope = dbRule.Scope,
            MetricKey = dbRule.MetricKey,
            Unit = dbRule.Unit,
            Severity = dbRule.Severity,
            Status = AlertIncidentStatus.Resolved,
            DataSource = MonitoringSamplerService.DataSourceDatabase,
            TriggeredAtUtc = outage.StartedAtUtc,
            TriggerReason = $"数据库就绪中断：{outage.FailureSummary}",
            TriggerValue = 0m,
            ThresholdSnapshot = dbRule.Threshold,
            ComparisonOperatorSnapshot = dbRule.ComparisonOperator,
            LastSampleAtUtc = recoveredAtUtc,
            LastObservedAtUtc = recoveredAtUtc,
            LastObservedValue = 1m,
            ResolvedAtUtc = recoveredAtUtc,
            ResolvedReason = "PostgreSQL 就绪探针恢复健康（ready=1）",
            CorrelationTraceId = outage.TraceId,
            RelatedResourceType = "SystemDependency",
            RelatedResourceId = "postgres",
            RowVersion = Guid.NewGuid(),
            CreatedAtUtc = recoveredAtUtc,
            UpdatedAtUtc = recoveredAtUtc
        };
        db.AlertIncidents.Add(resolvedIncident);
        StageAlertAudit(
            action: "alerts.resolved",
            incident: resolvedIncident,
            traceId: outage.TraceId);
        await Task.CompletedTask;
    }

    private void StageAlertAudit(string action, AlertIncident incident, string? traceId)
    {
        var effectiveTraceId = !string.IsNullOrWhiteSpace(traceId)
            ? traceId
            : incident.CorrelationTraceId ?? $"monitoring:{incident.Id:N}";
        auditWriter?.Stage(
            new AuditEventCommand(
                null,
                "system",
                action,
                "AlertIncident",
                incident.Id.ToString("D"),
                "Success",
                effectiveTraceId,
                new Dictionary<string, object?>
                {
                    ["alertIncidentId"] = incident.Id,
                    ["alertRuleKey"] = incident.RuleKey,
                    ["alertScope"] = incident.Scope,
                    ["alertStatus"] = incident.Status.ToString()
                }));
    }

    public async Task EnsureDefaultRulesExistAsync(DateTime utcNow, CancellationToken ct)
    {
        var existingKeys = await db.AlertRules
            .AsNoTracking()
            .Select(r => r.RuleKey)
            .ToListAsync(ct);

        var keySet = existingKeys.ToHashSet(StringComparer.Ordinal);
        var added = false;
        foreach (var spec in DefaultAlertRuleCatalog.All)
        {
            if (keySet.Contains(spec.RuleKey))
            {
                continue;
            }

            db.AlertRules.Add(DefaultAlertRuleCatalog.CreateEntity(spec, utcNow));
            added = true;
        }

        if (!added)
        {
            return;
        }

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            db.ChangeTracker.Clear();
        }
    }

    private sealed record MetricEvaluationInput(
        bool CanEvaluate,
        decimal? ObservedValue,
        long? SampleCount,
        DateTime? SampleAtUtc,
        string DataSource);

    private static MetricEvaluationInput ExtractEvaluationInput(
        AlertRule rule,
        (SignalSampleRecord<DatabaseProbeSample> Database,
            SignalSampleRecord<FileStorageProbeSample> FileStorage,
            SignalSampleRecord<ApiPerformanceSample> ApiPerformance,
            SignalSampleRecord<BackgroundProcessingSample> BackgroundProcessing,
            PendingDatabaseOutage? PendingDbOutage) snap,
        RuntimeHttpMetricsStore httpMetricsStore)
    {
        switch (rule.MetricKey)
        {
            case DefaultAlertRuleCatalog.MetricDatabaseReady:
                if (!snap.Database.LastAttemptAtUtc.HasValue)
                {
                    return new(false, null, null, null, MonitoringSamplerService.DataSourceDatabase);
                }
                if (!snap.Database.LastAttemptSucceeded)
                {
                    return new(true, 0m, 1, snap.Database.LastAttemptAtUtc.Value, MonitoringSamplerService.DataSourceDatabase);
                }
                return snap.Database.LastSuccessValue is not null && snap.Database.LastSuccessAtUtc.HasValue
                    ? new(true, snap.Database.LastSuccessValue.Ready ? 1m : 0m, 1, snap.Database.LastSuccessAtUtc.Value, MonitoringSamplerService.DataSourceDatabase)
                    : new(false, null, null, null, MonitoringSamplerService.DataSourceDatabase);

            case DefaultAlertRuleCatalog.MetricFileStorageReady:
                if (!snap.FileStorage.LastAttemptSucceeded || snap.FileStorage.LastSuccessValue is null || !snap.FileStorage.LastSuccessAtUtc.HasValue)
                {
                    return new(false, null, null, null, MonitoringSamplerService.DataSourceFileStorage);
                }
                return new(true, snap.FileStorage.LastSuccessValue.Ready ? 1m : 0m, 1, snap.FileStorage.LastSuccessAtUtc.Value, MonitoringSamplerService.DataSourceFileStorage);

            case DefaultAlertRuleCatalog.MetricApiServerErrorRatePct:
                if (!snap.ApiPerformance.LastAttemptSucceeded || snap.ApiPerformance.LastSuccessValue is null || !snap.ApiPerformance.LastSuccessAtUtc.HasValue)
                {
                    return new(false, null, null, null, MonitoringSamplerService.DataSourceApiWindow);
                }
                var apiErr = snap.ApiPerformance.LastSuccessValue;
                var errTotal = apiErr.TotalRequests;
                var errRate = apiErr.ServerErrorRatePercent;
                if (rule.ObservationWindowSeconds != apiErr.WindowSeconds)
                {
                    var ruleWin = httpMetricsStore.GetSnapshot(rule.ObservationWindowSeconds, maxRoutes: 1);
                    errTotal = ruleWin.TotalRequests;
                    errRate = ruleWin.ServerErrorRatePercent;
                }
                if (errTotal <= 0 || errTotal < rule.MinSampleCount || !errRate.HasValue)
                {
                    return new(false, null, errTotal, snap.ApiPerformance.LastSuccessAtUtc.Value, MonitoringSamplerService.DataSourceApiWindow);
                }
                return new(true, Convert.ToDecimal(errRate.Value, CultureInfo.InvariantCulture), errTotal, snap.ApiPerformance.LastSuccessAtUtc.Value, MonitoringSamplerService.DataSourceApiWindow);

            case DefaultAlertRuleCatalog.MetricApiP95LatencyMs:
                if (!snap.ApiPerformance.LastAttemptSucceeded || snap.ApiPerformance.LastSuccessValue is null || !snap.ApiPerformance.LastSuccessAtUtc.HasValue)
                {
                    return new(false, null, null, null, MonitoringSamplerService.DataSourceApiWindow);
                }
                var apiLat = snap.ApiPerformance.LastSuccessValue;
                var latTotal = apiLat.TotalRequests;
                var p95 = apiLat.P95LatencyMs;
                if (rule.ObservationWindowSeconds != apiLat.WindowSeconds)
                {
                    var ruleWin = httpMetricsStore.GetSnapshot(rule.ObservationWindowSeconds, maxRoutes: 1);
                    latTotal = ruleWin.TotalRequests;
                    p95 = ruleWin.P95LatencyMs;
                }
                if (latTotal <= 0 || latTotal < rule.MinSampleCount || !p95.HasValue)
                {
                    return new(false, null, latTotal, snap.ApiPerformance.LastSuccessAtUtc.Value, MonitoringSamplerService.DataSourceApiWindow);
                }
                return new(true, Convert.ToDecimal(p95.Value, CultureInfo.InvariantCulture), latTotal, snap.ApiPerformance.LastSuccessAtUtc.Value, MonitoringSamplerService.DataSourceApiWindow);

            case DefaultAlertRuleCatalog.MetricJobsExecutableCount:
                if (!snap.BackgroundProcessing.LastAttemptSucceeded || snap.BackgroundProcessing.LastSuccessValue is null || !snap.BackgroundProcessing.LastSuccessAtUtc.HasValue)
                {
                    return new(false, null, null, null, MonitoringSamplerService.DataSourceBackgroundQueue);
                }
                return new(true, snap.BackgroundProcessing.LastSuccessValue.ExecutableNowCount, null, snap.BackgroundProcessing.LastSuccessAtUtc.Value, MonitoringSamplerService.DataSourceBackgroundQueue);

            case DefaultAlertRuleCatalog.MetricWorkerActiveServers:
                if (!snap.BackgroundProcessing.LastAttemptSucceeded || snap.BackgroundProcessing.LastSuccessValue is null || !snap.BackgroundProcessing.LastSuccessAtUtc.HasValue)
                {
                    return new(false, null, null, null, MonitoringSamplerService.DataSourceBackgroundQueue);
                }
                var bg = snap.BackgroundProcessing.LastSuccessValue;
                if (!bg.HangfireServerEnabled)
                {
                    return new(false, null, null, snap.BackgroundProcessing.LastSuccessAtUtc.Value, MonitoringSamplerService.DataSourceBackgroundQueue);
                }
                return new(true, bg.ActiveServerCount, null, snap.BackgroundProcessing.LastSuccessAtUtc.Value, MonitoringSamplerService.DataSourceBackgroundQueue);

            default:
                return new(false, null, null, null, "unknown");
        }
    }

    private static string BuildTriggerReason(AlertRule rule, decimal observed, long? sampleCount)
    {
        var expr = AlertComparisonOperators.FormatExpression(rule.ComparisonOperator, rule.Threshold, rule.Unit);
        var sampleSuffix = sampleCount.HasValue ? $"（窗口样本量：{sampleCount.Value}）" : string.Empty;
        return $"指标 {rule.MetricKey} 观测值 {observed:0.####} {rule.Unit} 连续 {rule.ConsecutiveBreachCount} 次满足触发条件 {expr}{sampleSuffix}".Trim();
    }

    private static string BuildResolvedReason(AlertRule rule, decimal observed, long? sampleCount)
    {
        var expr = AlertComparisonOperators.FormatExpression(rule.ComparisonOperator, rule.Threshold, rule.Unit);
        var sampleSuffix = sampleCount.HasValue ? $"（窗口样本量：{sampleCount.Value}）" : string.Empty;
        return $"新有效样本证明指标 {rule.MetricKey} 恢复至 {observed:0.####} {rule.Unit}，已不再满足触发条件 {expr}{sampleSuffix}".Trim();
    }

    internal static DateTime NormalizeToUtc(DateTime value) => value.Kind switch
    {
        DateTimeKind.Utc => value,
        DateTimeKind.Local => value.ToUniversalTime(),
        _ => DateTime.SpecifyKind(value, DateTimeKind.Utc)
    };

    [LoggerMessage(Level = LogLevel.Warning, Message = "Alert evaluation skipped save due to concurrent open incident insertion.")]
    private static partial void LogConcurrentIncidentCollision(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Alert rule evaluation failed during monitoring sample cycle.")]
    private static partial void LogEvaluationFailure(ILogger logger, Exception exception);
}
