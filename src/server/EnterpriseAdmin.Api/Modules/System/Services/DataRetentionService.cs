using System.Diagnostics;
using System.Linq.Expressions;
using System.Text.Json;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Audit.Services;
using EnterpriseAdmin.Api.Modules.Jobs.Contracts;
using EnterpriseAdmin.Api.Modules.Monitoring.Entities;
using EnterpriseAdmin.Api.Modules.Permissions.Services;
using EnterpriseAdmin.Api.Modules.System.Dtos;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.Api.Modules.System.Services;

public sealed record DataRetentionRunResult(
    bool Skipped,
    long TotalDeleted,
    IReadOnlyDictionary<string, long> DeletedByTable,
    long DurationMs);

public sealed class DataRetentionService
{
    public const string TemplateKey = "system.data_retention_cleanup";
    public const int DefaultBatchSize = 2000;
    public const int DefaultMaxRowsPerTable = 50_000;

    private static readonly string[] CompletedJobStatuses = ["Succeeded", "Failed", "Cancelled"];

    private readonly AppDbContext _dbContext;
    private readonly ISecurityPolicyProvider _policyProvider;
    private readonly IAuthorizationScopeService _authScope;
    private readonly IAuditWriter _auditWriter;
    private readonly TimeProvider _timeProvider;

    public DataRetentionService(
        AppDbContext dbContext,
        ISecurityPolicyProvider policyProvider,
        IAuthorizationScopeService authScope,
        IAuditWriter auditWriter,
        TimeProvider? timeProvider = null)
    {
        _dbContext = dbContext;
        _policyProvider = policyProvider;
        _authScope = authScope;
        _auditWriter = auditWriter;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public async Task<RetentionPreviewDto> PreviewAsync(Guid actorUserId, CancellationToken ct)
    {
        await _authScope.RequirePermissionWithContextAsync(actorUserId, SystemModule.SettingsManage, ct);
        return await EvaluatePreviewAsync(ct);
    }

    public async Task<RetentionPreviewDto> EvaluatePreviewAsync(CancellationToken ct)
    {
        var policy = await _policyProvider.GetSnapshotAsync(ct);
        var nowUtc = _timeProvider.GetUtcNow().UtcDateTime;

        var auditDays = Math.Max(30, policy.AuditRetentionDays);
        var loginLogDays = Math.Max(30, policy.LoginLogRetentionDays);
        var exceptionLogDays = Math.Max(7, policy.ExceptionLogRetentionDays);
        var diffLogDays = Math.Max(7, policy.DiffLogRetentionDays);
        var requestLogDays = Math.Max(3, policy.RequestLogRetentionDays);
        var messageLogDays = Math.Max(7, policy.MessageLogRetentionDays);
        var eventLogDays = Math.Max(7, policy.EventLogRetentionDays);
        var fileLogDays = Math.Max(7, policy.FileLogRetentionDays);
        var sessionDays = Math.Max(7, policy.RevokedSessionRetentionDays);
        var notificationDays = Math.Max(7, policy.ReadNotificationRetentionDays);
        var jobExecDays = Math.Max(7, policy.JobExecutionRetentionDays);
        var monitoringDays = Math.Max(7, policy.MonitoringSampleRetentionDays);

        var auditCutoff = nowUtc.AddDays(-auditDays);
        var loginCutoff = nowUtc.AddDays(-loginLogDays);
        var exceptionCutoff = nowUtc.AddDays(-exceptionLogDays);
        var diffCutoff = nowUtc.AddDays(-diffLogDays);
        var requestCutoff = nowUtc.AddDays(-requestLogDays);
        var messageCutoff = nowUtc.AddDays(-messageLogDays);
        var eventCutoff = nowUtc.AddDays(-eventLogDays);
        var fileCutoff = nowUtc.AddDays(-fileLogDays);
        var sessionCutoff = nowUtc.AddDays(-sessionDays);
        var notificationCutoff = nowUtc.AddDays(-notificationDays);
        var jobExecCutoff = nowUtc.AddDays(-jobExecDays);
        var monitoringCutoff = nowUtc.AddDays(-monitoringDays);

        var auditQuery = _dbContext.AuditEvents.AsNoTracking().Where(x => x.CreatedAtUtc < auditCutoff);
        var loginQuery = _dbContext.LoginLogs.AsNoTracking().Where(x => x.CreatedAtUtc < loginCutoff);
        var exceptionQuery = _dbContext.ExceptionLogs.AsNoTracking().Where(x => x.CreatedAtUtc < exceptionCutoff);
        var diffQuery = _dbContext.DataDiffLogs.AsNoTracking().Where(x => x.CreatedAtUtc < diffCutoff);
        var requestQuery = _dbContext.RequestLogs.AsNoTracking().Where(x => x.CreatedAtUtc < requestCutoff);
        var messageQuery = _dbContext.MessageLogs.AsNoTracking().Where(x => x.CreatedAtUtc < messageCutoff);
        var eventQuery = _dbContext.EventLogs.AsNoTracking().Where(x => x.CreatedAtUtc < eventCutoff);
        var fileQuery = _dbContext.FileLogs.AsNoTracking().Where(x => x.CreatedAtUtc < fileCutoff);
        var sessionQuery = _dbContext.UserSessions.AsNoTracking().Where(x =>
            (x.RevokedAtUtc != null && x.RevokedAtUtc < sessionCutoff)
            || x.AbsoluteExpiresAtUtc < sessionCutoff);
        var notificationQuery = _dbContext.Notifications.AsNoTracking().Where(x =>
            x.IsRead && (x.ReadAtUtc ?? x.CreatedAtUtc) < notificationCutoff);
        var jobExecQuery = _dbContext.JobExecutions.AsNoTracking().Where(x =>
            CompletedJobStatuses.Contains(x.Status) && (x.FinishedAtUtc ?? x.StartedAtUtc) < jobExecCutoff);
        var monitoringQuery = _dbContext.AlertIncidents.AsNoTracking().Where(x =>
            x.Status == AlertIncidentStatus.Resolved && (x.ResolvedAtUtc ?? x.UpdatedAtUtc) < monitoringCutoff);

        var tables = new List<RetentionTablePreviewDto>
        {
            new(
                "audit_events",
                "操作日志（审计）",
                auditDays,
                auditCutoff,
                await auditQuery.LongCountAsync(ct),
                await auditQuery.OrderBy(x => x.CreatedAtUtc).Select(x => (DateTime?)x.CreatedAtUtc).FirstOrDefaultAsync(ct)),
            new(
                "login_logs",
                "登录日志",
                loginLogDays,
                loginCutoff,
                await loginQuery.LongCountAsync(ct),
                await loginQuery.OrderBy(x => x.CreatedAtUtc).Select(x => (DateTime?)x.CreatedAtUtc).FirstOrDefaultAsync(ct)),
            new(
                "exception_logs",
                "异常日志",
                exceptionLogDays,
                exceptionCutoff,
                await exceptionQuery.LongCountAsync(ct),
                await exceptionQuery.OrderBy(x => x.CreatedAtUtc).Select(x => (DateTime?)x.CreatedAtUtc).FirstOrDefaultAsync(ct)),
            new(
                "diff_logs",
                "差异日志",
                diffLogDays,
                diffCutoff,
                await diffQuery.LongCountAsync(ct),
                await diffQuery.OrderBy(x => x.CreatedAtUtc).Select(x => (DateTime?)x.CreatedAtUtc).FirstOrDefaultAsync(ct)),
            new(
                "request_logs",
                "请求日志",
                requestLogDays,
                requestCutoff,
                await requestQuery.LongCountAsync(ct),
                await requestQuery.OrderBy(x => x.CreatedAtUtc).Select(x => (DateTime?)x.CreatedAtUtc).FirstOrDefaultAsync(ct)),
            new(
                "message_logs",
                "消息日志",
                messageLogDays,
                messageCutoff,
                await messageQuery.LongCountAsync(ct),
                await messageQuery.OrderBy(x => x.CreatedAtUtc).Select(x => (DateTime?)x.CreatedAtUtc).FirstOrDefaultAsync(ct)),
            new(
                "event_logs",
                "事件日志",
                eventLogDays,
                eventCutoff,
                await eventQuery.LongCountAsync(ct),
                await eventQuery.OrderBy(x => x.CreatedAtUtc).Select(x => (DateTime?)x.CreatedAtUtc).FirstOrDefaultAsync(ct)),
            new(
                "file_logs",
                "文件日志",
                fileLogDays,
                fileCutoff,
                await fileQuery.LongCountAsync(ct),
                await fileQuery.OrderBy(x => x.CreatedAtUtc).Select(x => (DateTime?)x.CreatedAtUtc).FirstOrDefaultAsync(ct)),
            new(
                "user_sessions",
                "已失效/过期会话",
                sessionDays,
                sessionCutoff,
                await sessionQuery.LongCountAsync(ct),
                await sessionQuery.OrderBy(x => x.CreatedAtUtc).Select(x => (DateTime?)x.CreatedAtUtc).FirstOrDefaultAsync(ct)),
            new(
                "notifications",
                "已读站内通知",
                notificationDays,
                notificationCutoff,
                await notificationQuery.LongCountAsync(ct),
                await notificationQuery.OrderBy(x => x.CreatedAtUtc).Select(x => (DateTime?)x.CreatedAtUtc).FirstOrDefaultAsync(ct)),
            new(
                "job_executions",
                "已完成任务执行记录",
                jobExecDays,
                jobExecCutoff,
                await jobExecQuery.LongCountAsync(ct),
                await jobExecQuery.OrderBy(x => x.StartedAtUtc).Select(x => (DateTime?)x.StartedAtUtc).FirstOrDefaultAsync(ct)),
            new(
                "alert_incidents",
                "已解决监控告警事件",
                monitoringDays,
                monitoringCutoff,
                await monitoringQuery.LongCountAsync(ct),
                await monitoringQuery.OrderBy(x => x.TriggeredAtUtc).Select(x => (DateTime?)x.TriggeredAtUtc).FirstOrDefaultAsync(ct)),
        };

        return new RetentionPreviewDto(policy.RetentionCleanupEnabled, nowUtc, tables);
    }

    public async Task<DataRetentionRunResult> RunCleanupAsync(
        bool force = false,
        int batchSize = DefaultBatchSize,
        int maxRowsPerTable = DefaultMaxRowsPerTable,
        string traceId = "system.retention",
        CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();
        var policy = await _policyProvider.GetSnapshotAsync(ct);

        if (!policy.RetentionCleanupEnabled && !force)
        {
            sw.Stop();
            await _auditWriter.WriteImmediateAsync(
                null,
                "System",
                "system.retention_cleanup",
                "DataRetention",
                TemplateKey,
                "Success",
                traceId,
                new Dictionary<string, object?>
                {
                    ["skipped"] = true,
                    ["deletedTotal"] = 0L,
                    ["durationMs"] = sw.ElapsedMilliseconds
                },
                ct);
            return new DataRetentionRunResult(true, 0, new Dictionary<string, long>(StringComparer.Ordinal), sw.ElapsedMilliseconds);
        }

        var nowUtc = _timeProvider.GetUtcNow().UtcDateTime;
        var effectiveBatch = Math.Clamp(batchSize, 1, 5000);
        var effectiveCap = Math.Max(effectiveBatch, maxRowsPerTable);

        var auditCutoff = nowUtc.AddDays(-Math.Max(30, policy.AuditRetentionDays));
        var loginCutoff = nowUtc.AddDays(-Math.Max(30, policy.LoginLogRetentionDays));
        var exceptionCutoff = nowUtc.AddDays(-Math.Max(7, policy.ExceptionLogRetentionDays));
        var diffCutoff = nowUtc.AddDays(-Math.Max(7, policy.DiffLogRetentionDays));
        var requestCutoff = nowUtc.AddDays(-Math.Max(3, policy.RequestLogRetentionDays));
        var messageCutoff = nowUtc.AddDays(-Math.Max(7, policy.MessageLogRetentionDays));
        var eventCutoff = nowUtc.AddDays(-Math.Max(7, policy.EventLogRetentionDays));
        var fileCutoff = nowUtc.AddDays(-Math.Max(7, policy.FileLogRetentionDays));
        var sessionCutoff = nowUtc.AddDays(-Math.Max(7, policy.RevokedSessionRetentionDays));
        var notificationCutoff = nowUtc.AddDays(-Math.Max(7, policy.ReadNotificationRetentionDays));
        var jobExecCutoff = nowUtc.AddDays(-Math.Max(7, policy.JobExecutionRetentionDays));
        var monitoringCutoff = nowUtc.AddDays(-Math.Max(7, policy.MonitoringSampleRetentionDays));

        var counts = new Dictionary<string, long>(StringComparer.Ordinal)
        {
            ["audit_events"] = await DeleteInBatchesAsync(
                _dbContext.AuditEvents,
                _dbContext.AuditEvents.Where(x => x.CreatedAtUtc < auditCutoff),
                x => x.Id,
                effectiveBatch,
                effectiveCap,
                ct),
            ["login_logs"] = await DeleteInBatchesAsync(
                _dbContext.LoginLogs,
                _dbContext.LoginLogs.Where(x => x.CreatedAtUtc < loginCutoff),
                x => x.Id,
                effectiveBatch,
                effectiveCap,
                ct),
            ["exception_logs"] = await DeleteInBatchesAsync(
                _dbContext.ExceptionLogs,
                _dbContext.ExceptionLogs.Where(x => x.CreatedAtUtc < exceptionCutoff),
                x => x.Id,
                effectiveBatch,
                effectiveCap,
                ct),
            ["diff_logs"] = await DeleteInBatchesAsync(
                _dbContext.DataDiffLogs,
                _dbContext.DataDiffLogs.Where(x => x.CreatedAtUtc < diffCutoff),
                x => x.Id,
                effectiveBatch,
                effectiveCap,
                ct),
            ["request_logs"] = await DeleteInBatchesAsync(
                _dbContext.RequestLogs,
                _dbContext.RequestLogs.Where(x => x.CreatedAtUtc < requestCutoff),
                x => x.Id,
                effectiveBatch,
                effectiveCap,
                ct),
            ["message_logs"] = await DeleteInBatchesAsync(
                _dbContext.MessageLogs,
                _dbContext.MessageLogs.Where(x => x.CreatedAtUtc < messageCutoff),
                x => x.Id,
                effectiveBatch,
                effectiveCap,
                ct),
            ["event_logs"] = await DeleteInBatchesAsync(
                _dbContext.EventLogs,
                _dbContext.EventLogs.Where(x => x.CreatedAtUtc < eventCutoff),
                x => x.Id,
                effectiveBatch,
                effectiveCap,
                ct),
            ["file_logs"] = await DeleteInBatchesAsync(
                _dbContext.FileLogs,
                _dbContext.FileLogs.Where(x => x.CreatedAtUtc < fileCutoff),
                x => x.Id,
                effectiveBatch,
                effectiveCap,
                ct),
            ["user_sessions"] = await DeleteInBatchesAsync(
                _dbContext.UserSessions,
                _dbContext.UserSessions.Where(x =>
                    (x.RevokedAtUtc != null && x.RevokedAtUtc < sessionCutoff)
                    || x.AbsoluteExpiresAtUtc < sessionCutoff),
                x => x.Id,
                effectiveBatch,
                effectiveCap,
                ct),
            ["notifications"] = await DeleteInBatchesAsync(
                _dbContext.Notifications,
                _dbContext.Notifications.Where(x => x.IsRead && (x.ReadAtUtc ?? x.CreatedAtUtc) < notificationCutoff),
                x => x.Id,
                effectiveBatch,
                effectiveCap,
                ct),
            ["job_executions"] = await DeleteInBatchesAsync(
                _dbContext.JobExecutions,
                _dbContext.JobExecutions.Where(x =>
                    CompletedJobStatuses.Contains(x.Status) && (x.FinishedAtUtc ?? x.StartedAtUtc) < jobExecCutoff),
                x => x.Id,
                effectiveBatch,
                effectiveCap,
                ct),
            ["alert_incidents"] = await DeleteInBatchesAsync(
                _dbContext.AlertIncidents,
                _dbContext.AlertIncidents.Where(x =>
                    x.Status == AlertIncidentStatus.Resolved && (x.ResolvedAtUtc ?? x.UpdatedAtUtc) < monitoringCutoff),
                x => x.Id,
                effectiveBatch,
                effectiveCap,
                ct)
        };

        var totalDeleted = counts.Values.Sum();
        sw.Stop();

        await _auditWriter.WriteImmediateAsync(
            null,
            "System",
            "system.retention_cleanup",
            "DataRetention",
            TemplateKey,
            "Success",
            traceId,
            new Dictionary<string, object?>
            {
                ["skipped"] = false,
                ["deletedTotal"] = totalDeleted,
                ["durationMs"] = sw.ElapsedMilliseconds,
                ["retentionSummary"] = JsonSerializer.Serialize(counts)
            },
            ct);

        return new DataRetentionRunResult(false, totalDeleted, counts, sw.ElapsedMilliseconds);
    }

    private async Task<long> DeleteInBatchesAsync<TEntity>(
        DbSet<TEntity> dbSet,
        IQueryable<TEntity> filteredQuery,
        Expression<Func<TEntity, Guid>> keySelector,
        int batchSize,
        int maxRows,
        CancellationToken ct)
        where TEntity : class
    {
        long deleted = 0;
        var isRelational = _dbContext.Database.IsRelational();

        while (deleted < maxRows)
        {
            var take = (int)Math.Min(batchSize, maxRows - deleted);
            if (isRelational)
            {
                var ids = await filteredQuery
                    .OrderBy(keySelector)
                    .Take(take)
                    .Select(keySelector)
                    .ToListAsync(ct);

                if (ids.Count == 0)
                {
                    break;
                }

                var param = keySelector.Parameters[0];
                var containsMethod = typeof(Enumerable)
                    .GetMethods()
                    .Single(m => m.Name == nameof(Enumerable.Contains) && m.GetParameters().Length == 2)
                    .MakeGenericMethod(typeof(Guid));
                var containsCall = Expression.Call(
                    containsMethod,
                    Expression.Constant(ids),
                    keySelector.Body);
                var predicate = Expression.Lambda<Func<TEntity, bool>>(containsCall, param);

                var removed = await dbSet.Where(predicate).ExecuteDeleteAsync(ct);
                deleted += removed;
                if (ids.Count < take)
                {
                    break;
                }
            }
            else
            {
                var batch = await filteredQuery
                    .OrderBy(keySelector)
                    .Take(take)
                    .ToListAsync(ct);

                if (batch.Count == 0)
                {
                    break;
                }

                dbSet.RemoveRange(batch);
                await _dbContext.SaveChangesAsync(ct);
                deleted += batch.Count;
                if (batch.Count < take)
                {
                    break;
                }
            }
        }

        return deleted;
    }
}

internal sealed class DataRetentionRecurringHandler(DataRetentionService retentionService) : IRecurringTaskHandler
{
    public RecurringTaskTemplateDescriptor Descriptor { get; } = new(
        TemplateKey: DataRetentionService.TemplateKey,
        DisplayName: "系统数据保留清理",
        Description: "按系统参数【数据保留】分组配置的天数，分批清理过期审计日志、登录日志、失效会话、已读通知、任务执行记录与已解决告警。",
        DefaultCron: "0 3 * * *",
        DefaultPayloadJson: "{}",
        OwnerModuleKey: "system",
        IsBuiltInDefault: true,
        DefaultTaskKey: DataRetentionService.TemplateKey,
        DefaultTaskName: "系统数据保留自动清理");

    public async Task ExecuteAsync(RecurringTaskExecutionContext context, CancellationToken ct)
    {
        var force = false;
        if (!string.IsNullOrWhiteSpace(context.PayloadJson))
        {
            using var doc = JsonDocument.Parse(context.PayloadJson);
            if (doc.RootElement.ValueKind == JsonValueKind.Object
                && doc.RootElement.TryGetProperty("force", out var forceProp)
                && forceProp.ValueKind == JsonValueKind.True)
            {
                force = true;
            }
        }

        await retentionService.RunCleanupAsync(
            force: force,
            traceId: $"recurring:{context.TaskKey}:{context.TaskId:N}",
            ct: ct);
    }
}
