using EnterpriseAdmin.Api.Common.Modules;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Jobs.Contracts;
using EnterpriseAdmin.Api.Modules.Jobs.Entities;
using EnterpriseAdmin.Api.Modules.Jobs.Services;
using EnterpriseAdmin.Api.Modules.Schedules.Configuration;
using EnterpriseAdmin.Api.Modules.Schedules.Domain;
using EnterpriseAdmin.Api.Modules.Schedules.Entities;
using EnterpriseAdmin.Api.Modules.System.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;

namespace EnterpriseAdmin.Api.Modules.Schedules.Services;

/// <summary>
/// Scans due job schedules atomically: creates schedule_run + BackgroundJob + advances NextRunAtUtc
/// in a single PostgreSQL transaction, then wakes JobWorkerService AFTER commit.
/// Separated from <see cref="ScheduleWorkerService"/> so integration tests can drive deterministic scans
/// with controllable TimeProvider and concurrent DI scopes.
/// </summary>
public sealed partial class ScheduleProcessor(
    IServiceScopeFactory scopeFactory,
    TimeProvider clock,
    IOptions<SchedulerOptions> options,
    ILogger<ScheduleProcessor> logger,
    IEnumerable<SchedulableJobSpec> jobSpecs,
    IModuleStateProvider? moduleStates = null)
{
    private readonly Dictionary<string, SchedulableJobSpec> _specs = jobSpecs
        .ToDictionary(s => s.JobType, StringComparer.Ordinal);
    private readonly SchedulerOptions _options = options.Value;

    public async Task<int> ScanDueAsync(CancellationToken ct)
    {
        if (moduleStates is not null && !await moduleStates.IsEnabledAsync(SchedulesModule.ModuleKey, ct))
        {
            return 0;
        }

        var processed = 0;
        var maxBatch = Math.Max(1, _options.MaxBatchPerScan);
        var excludedIds = new HashSet<Guid>();
        while (processed < maxBatch && !ct.IsCancellationRequested)
        {
            var outcome = await ScanOneAsync(excludedIds, ct);
            if (!outcome.Found)
            {
                break;
            }
            if (outcome.Counted)
            {
                processed++;
            }
        }
        return processed;
    }

    private sealed record ScanOutcome(bool Found, bool Counted);

    private async Task<ScanOutcome> ScanOneAsync(HashSet<Guid> excludedIds, CancellationToken ct)
    {
        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var queue = scope.ServiceProvider.GetRequiredService<JobQueue>();
        var inbox = scope.ServiceProvider.GetRequiredService<IInbox>();
        var callbacks = scope.ServiceProvider.GetServices<IScheduledResourceCallback>()
            .ToDictionary(c => c.ResourceType, StringComparer.Ordinal);
        var stateProvider = moduleStates ?? scope.ServiceProvider.GetService<IModuleStateProvider>();
        var now = clock.GetUtcNow().UtcDateTime;

        string? jobTypeToWake = null;
        await using var tx = db.Database.IsRelational()
            ? await db.Database.BeginTransactionAsync(ct)
            : null;

        var schedule = await ClaimDueScheduleAsync(db, now, excludedIds, ct);
        if (schedule is null)
        {
            return new(false, false);
        }

        excludedIds.Add(schedule.Id);
        var dueSlotUtc = schedule.NextRunAtUtc!.Value;

        try
        {
            // 1. Verify owning module is enabled (Draining/Disabled blocks new schedule triggers)
            if (stateProvider is not null)
            {
                var sourceStatus = await stateProvider.GetStatusAsync(schedule.SourceModuleKey, ct);
                if (sourceStatus != ModuleRuntimeStatus.Enabled)
                {
                    if (await TryRecordRunAsync(db, schedule, dueSlotUtc, ScheduleRunStatus.Skipped, "MODULE_DISABLED", null, null, now, ct))
                    {
                        AdvanceNextRunAfterSkip(schedule, dueSlotUtc, now);
                        schedule.LastRunAtUtc = now;
                        schedule.LastRunStatus = nameof(ScheduleRunStatus.Skipped);
                        await db.SaveChangesAsync(ct);
                        if (tx is not null) await tx.CommitAsync(ct);
                        return new(true, true);
                    }
                    if (tx is not null) await tx.RollbackAsync(ct);
                    return new(true, false);
                }
            }

            // 2. Verify owner is still active for Owner-identity schedules
            if (schedule.ExecutionIdentity == ScheduleExecutionIdentity.Owner)
            {
                var ownerActive = await db.Users.AsNoTracking()
                    .AnyAsync(u => u.Id == schedule.OwnerId && u.IsActive, ct);
                if (!ownerActive)
                {
                    schedule.Status = ScheduleStatus.Paused;
                    schedule.PauseReason = "OWNER_DEACTIVATED";
                    schedule.NeedsHandover = true;
                    await TryRecordRunAsync(db, schedule, dueSlotUtc, ScheduleRunStatus.Skipped, "OWNER_DEACTIVATED", null,
                        "计划负责人已停用，计划已自动暂停并等待移交", now, ct);
                    schedule.LastRunAtUtc = now;
                    schedule.LastRunStatus = nameof(ScheduleRunStatus.Skipped);
                    await db.SaveChangesAsync(ct);
                    if (tx is not null) await tx.CommitAsync(ct);
                    return new(true, true);
                }
            }

            // 3. Validate handler registration & payload version
            var hasSpec = _specs.TryGetValue(schedule.JobType, out var spec);
            var hasHandler = scope.ServiceProvider.GetKeyedService<IJobHandler>(schedule.JobType) is not null;
            if (!hasSpec || !hasHandler)
            {
                var err = $"任务处理器未注册或所属模块未装入：{schedule.JobType}";
                await TryRecordRunAsync(db, schedule, dueSlotUtc, ScheduleRunStatus.Failed, "HANDLER_NOT_FOUND", null, err, now, ct);
                AdvanceNextRunAfterFailureOrRun(schedule, dueSlotUtc, now);
                schedule.LastRunAtUtc = now;
                schedule.LastRunStatus = nameof(ScheduleRunStatus.Failed);
                inbox.Stage(schedule.OwnerId, new NotificationMessage("schedule.handlerNotFound",
                    new() { ["name"] = schedule.Name, ["jobType"] = schedule.JobType }), "/operations/schedules",
                    $"schedule-fail:{schedule.Id}:{dueSlotUtc:O}", now);
                await db.SaveChangesAsync(ct);
                if (tx is not null) await tx.CommitAsync(ct);
                return new(true, true);
            }

            if (!spec!.SupportedPayloadVersions.Contains(schedule.PayloadVersion))
            {
                var err = $"不支持的任务参数版本：{schedule.JobType} v{schedule.PayloadVersion}";
                await TryRecordRunAsync(db, schedule, dueSlotUtc, ScheduleRunStatus.Failed, "PAYLOAD_VERSION_UNSUPPORTED", null, err, now, ct);
                AdvanceNextRunAfterFailureOrRun(schedule, dueSlotUtc, now);
                schedule.LastRunAtUtc = now;
                schedule.LastRunStatus = nameof(ScheduleRunStatus.Failed);
                inbox.Stage(schedule.OwnerId, new NotificationMessage("schedule.payloadVersionUnsupported",
                    new() { ["name"] = schedule.Name }), "/operations/schedules",
                    $"schedule-fail:{schedule.Id}:{dueSlotUtc:O}", now);
                await db.SaveChangesAsync(ct);
                if (tx is not null) await tx.CommitAsync(ct);
                return new(true, true);
            }

            // 4. Expiration check (e.g., one-shot scheduled announcement past PublishExpiresAtUtc)
            if (schedule.ExpiresAtUtc.HasValue && now >= schedule.ExpiresAtUtc.Value)
            {
                var expireReason = "计划已超过有效期，未再执行";
                await TryRecordRunAsync(db, schedule, dueSlotUtc, ScheduleRunStatus.Expired, "SCHEDULE_EXPIRED", null, expireReason, now, ct);
                schedule.Status = ScheduleStatus.Expired;
                schedule.NextRunAtUtc = null;
                schedule.LastRunAtUtc = now;
                schedule.LastRunStatus = nameof(ScheduleRunStatus.Expired);
                if (schedule.SourceResourceType is not null && schedule.SourceResourceId is not null
                    && callbacks.TryGetValue(schedule.SourceResourceType, out var callback))
                {
                    await callback.OnScheduleExpiredAsync(db, schedule.SourceResourceId, expireReason, now, ct);
                }
                inbox.Stage(schedule.OwnerId, new NotificationMessage("schedule.expired",
                    new() { ["name"] = schedule.Name }), "/operations/schedules",
                    $"schedule-expired:{schedule.Id}:{dueSlotUtc:O}", now);
                await db.SaveChangesAsync(ct);
                if (tx is not null) await tx.CommitAsync(ct);
                return new(true, true);
            }

            // 5. Cron DST-gap & Misfire evaluation
            if (schedule.ScheduleKind == ScheduleKind.Cron)
            {
                var tz = CronScheduleCalculator.ResolveTimeZone(schedule.Timezone);
                var cron = CronScheduleCalculator.Parse(schedule.CronExpression!);

                // Check if dueSlotUtc itself represents a DST spring-forward gap occurrence
                var slotOccurrence = CronScheduleCalculator.GetNextOccurrence(cron, tz, dueSlotUtc.AddSeconds(-1), includeSkippedDstGaps: true);
                if (slotOccurrence is { Kind: CronOccurrenceKind.SkippedDstGap } && slotOccurrence.SlotUtc == dueSlotUtc)
                {
                    await TryRecordRunAsync(db, schedule, dueSlotUtc, ScheduleRunStatus.Skipped, "DST_NONEXISTENT_TIME", null,
                        slotOccurrence.Note, now, ct);
                    schedule.NextRunAtUtc = ComputeNextCronSlotUtc(cron, tz, dueSlotUtc);
                    schedule.LastRunAtUtc = now;
                    schedule.LastRunStatus = nameof(ScheduleRunStatus.Skipped);
                    await db.SaveChangesAsync(ct);
                    if (tx is not null) await tx.CommitAsync(ct);
                    return new(true, true);
                }

                // Multi-interval outage / misfire check (no blind N-catchup)
                var grace = TimeSpan.FromSeconds(Math.Max(1, _options.MisfireGraceSeconds));
                var nextAfterDue = CronScheduleCalculator.GetNextFireUtc(cron, tz, dueSlotUtc);
                var isMisfired = (now - dueSlotUtc) > grace && (nextAfterDue is null || nextAfterDue.Value <= now);
                if (isMisfired)
                {
                    if (schedule.MisfirePolicy == ScheduleMisfirePolicy.Skip)
                    {
                        await TryRecordRunAsync(db, schedule, dueSlotUtc, ScheduleRunStatus.Skipped, "MISFIRE_SKIPPED", null,
                            "服务中断期间错过该计划周期，已按策略跳过并推进至下一次计划时间", now, ct);
                        schedule.NextRunAtUtc = ComputeNextCronSlotUtc(cron, tz, now);
                        schedule.LastRunAtUtc = now;
                        schedule.LastRunStatus = nameof(ScheduleRunStatus.Skipped);
                        await db.SaveChangesAsync(ct);
                        if (tx is not null) await tx.CommitAsync(ct);
                        return new(true, true);
                    }
                    if (schedule.MisfirePolicy == ScheduleMisfirePolicy.Expire)
                    {
                        await TryRecordRunAsync(db, schedule, dueSlotUtc, ScheduleRunStatus.Expired, "MISFIRE_EXPIRED", null,
                            "错过执行窗口，已按策略标记过期", now, ct);
                        schedule.NextRunAtUtc = ComputeNextCronSlotUtc(cron, tz, now);
                        schedule.LastRunAtUtc = now;
                        schedule.LastRunStatus = nameof(ScheduleRunStatus.Expired);
                        await db.SaveChangesAsync(ct);
                        if (tx is not null) await tx.CommitAsync(ct);
                        return new(true, true);
                    }
                    // CoalesceOnce: execute ONCE for this slot and jump NextRunAtUtc past now (never replay N intermediate ticks).
                }
            }
            else if (schedule.ScheduleKind == ScheduleKind.OneShot
                && schedule.MisfirePolicy == ScheduleMisfirePolicy.Expire
                && (now - dueSlotUtc) > TimeSpan.FromSeconds(Math.Max(1, _options.MisfireGraceSeconds))
                && schedule.ExpiresAtUtc is null)
            {
                // Only expire misfired one-shot when no explicit future ExpiresAtUtc allows execution.
                // (If ExpiresAtUtc is set and now < ExpiresAtUtc, step 4 already let it through.)
            }

            // 6. Overlap check (default Skip)
            if (schedule.OverlapPolicy == ScheduleOverlapPolicy.Skip)
            {
                var hasActiveRun = await db.Set<ScheduleRun>()
                    .AsNoTracking()
                    .AnyAsync(r => r.ScheduleId == schedule.Id
                        && (r.Status == ScheduleRunStatus.Pending || r.Status == ScheduleRunStatus.Running), ct);
                if (hasActiveRun)
                {
                    await TryRecordRunAsync(db, schedule, dueSlotUtc, ScheduleRunStatus.Skipped, "OVERLAP_ACTIVE", null,
                        "上一执行实例仍在运行或排队中，已跳过本次触发", now, ct);
                    AdvanceNextRunAfterSkip(schedule, dueSlotUtc, now);
                    schedule.LastRunAtUtc = now;
                    schedule.LastRunStatus = nameof(ScheduleRunStatus.Skipped);
                    await db.SaveChangesAsync(ct);
                    if (tx is not null) await tx.CommitAsync(ct);
                    return new(true, true);
                }
            }

            // 7. Atomic commit: insert schedule_run + BackgroundJob + advance NextRunAtUtc in ONE transaction
            var runId = Guid.CreateVersion7();
            var correlationId = $"sched:{schedule.Id:N}:{runId:N}";
            var dedupKey = $"schedule:{schedule.Id:N}:{dueSlotUtc:yyyyMMddHHmmssfff}";
            var job = queue.StageRawEnqueue(
                ownerId: schedule.OwnerId,
                jobType: schedule.JobType,
                payloadJson: schedule.PayloadJson,
                dedupKey: dedupKey,
                correlationId: correlationId,
                payloadVersion: schedule.PayloadVersion,
                scheduleRunId: runId);

            var run = new ScheduleRun
            {
                Id = runId,
                ScheduleId = schedule.Id,
                TriggerType = ScheduleRunTriggerType.Scheduled,
                ScheduledAtUtc = dueSlotUtc,
                Status = ScheduleRunStatus.Pending,
                JobId = job.Id,
                PayloadVersion = schedule.PayloadVersion,
                Attempts = 0,
                CorrelationId = correlationId,
                CreatedAtUtc = now,
                UpdatedAtUtc = now
            };
            db.Set<ScheduleRun>().Add(run);

            AdvanceNextRunAfterFailureOrRun(schedule, dueSlotUtc, now);
            schedule.LastRunAtUtc = now;
            schedule.LastRunStatus = nameof(ScheduleRunStatus.Pending);

            await db.SaveChangesAsync(ct);
            if (tx is not null)
            {
                await tx.CommitAsync(ct);
            }
            jobTypeToWake = schedule.JobType;
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            if (tx is not null)
            {
                await tx.RollbackAsync(ct);
            }
            LogDuplicateSlotSkipped(logger, schedule.Id, dueSlotUtc);
            return new(true, false);
        }

        // Wake worker STRICTLY AFTER transaction commit succeeds.
        if (jobTypeToWake is not null)
        {
            queue.NotifyCommitted(jobTypeToWake);
        }

        return new(true, true);
    }

    private static async Task<JobSchedule?> ClaimDueScheduleAsync(
        AppDbContext db,
        DateTime now,
        HashSet<Guid> excludedIds,
        CancellationToken ct)
    {
        var excludedArray = excludedIds.ToArray();
        var hasExcluded = excludedArray.Length > 0;
        if (db.Database.IsRelational())
        {
            var rows = await db.Set<JobSchedule>().FromSqlInterpolated($"""
                SELECT * FROM job_schedules
                WHERE "Status" = {(int)ScheduleStatus.Active}
                  AND "NextRunAtUtc" IS NOT NULL
                  AND "NextRunAtUtc" <= {now}
                  AND ({!hasExcluded} OR NOT ("Id" = ANY({excludedArray})))
                ORDER BY "NextRunAtUtc", "Id"
                LIMIT 1
                FOR UPDATE SKIP LOCKED
                """).ToListAsync(ct);
            return rows.SingleOrDefault();
        }

        return await db.Set<JobSchedule>()
            .Where(s => s.Status == ScheduleStatus.Active
                && s.NextRunAtUtc != null
                && s.NextRunAtUtc <= now
                && (!hasExcluded || !excludedArray.Contains(s.Id)))
            .OrderBy(s => s.NextRunAtUtc)
            .ThenBy(s => s.Id)
            .FirstOrDefaultAsync(ct);
    }

    private static async Task<bool> TryRecordRunAsync(
        AppDbContext db,
        JobSchedule schedule,
        DateTime scheduledAtUtc,
        ScheduleRunStatus status,
        string? skipReason,
        Guid? jobId,
        string? errorMessage,
        DateTime now,
        CancellationToken ct)
    {
        var exists = await db.Set<ScheduleRun>()
            .AsNoTracking()
            .AnyAsync(r => r.ScheduleId == schedule.Id && r.ScheduledAtUtc == scheduledAtUtc, ct);
        if (exists) return false;

        db.Set<ScheduleRun>().Add(new ScheduleRun
        {
            Id = Guid.CreateVersion7(),
            ScheduleId = schedule.Id,
            TriggerType = ScheduleRunTriggerType.Scheduled,
            ScheduledAtUtc = scheduledAtUtc,
            Status = status,
            SkipReason = skipReason,
            JobId = jobId,
            PayloadVersion = schedule.PayloadVersion,
            Attempts = 0,
            StartedAtUtc = status is ScheduleRunStatus.Skipped or ScheduleRunStatus.Expired ? now : null,
            FinishedAtUtc = status is ScheduleRunStatus.Skipped or ScheduleRunStatus.Expired or ScheduleRunStatus.Failed ? now : null,
            ErrorMessage = errorMessage is { Length: > 950 } ? errorMessage[..950] : errorMessage,
            CorrelationId = $"sched:{schedule.Id:N}:{scheduledAtUtc:yyyyMMddHHmmss}",
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        });
        return true;
    }

    private static void AdvanceNextRunAfterSkip(JobSchedule schedule, DateTime dueSlotUtc, DateTime now)
    {
        if (schedule.ScheduleKind == ScheduleKind.OneShot)
        {
            schedule.Status = ScheduleStatus.Completed;
            schedule.NextRunAtUtc = null;
            return;
        }

        var tz = CronScheduleCalculator.ResolveTimeZone(schedule.Timezone);
        var cron = CronScheduleCalculator.Parse(schedule.CronExpression!);
        var anchor = dueSlotUtc > now ? dueSlotUtc : now;
        schedule.NextRunAtUtc = ComputeNextCronSlotUtc(cron, tz, anchor);
    }

    private static void AdvanceNextRunAfterFailureOrRun(JobSchedule schedule, DateTime dueSlotUtc, DateTime now)
    {
        if (schedule.ScheduleKind == ScheduleKind.OneShot)
        {
            schedule.Status = ScheduleStatus.Completed;
            schedule.NextRunAtUtc = null;
            return;
        }

        var tz = CronScheduleCalculator.ResolveTimeZone(schedule.Timezone);
        var cron = CronScheduleCalculator.Parse(schedule.CronExpression!);
        var anchor = schedule.MisfirePolicy == ScheduleMisfirePolicy.CoalesceOnce && now > dueSlotUtc
            ? now
            : (dueSlotUtc > now ? dueSlotUtc : now);
        schedule.NextRunAtUtc = ComputeNextCronSlotUtc(cron, tz, anchor);
    }

    public static DateTime? ComputeNextCronSlotUtc(ParsedCronExpression cron, TimeZoneInfo tz, DateTime afterUtc) =>
        CronScheduleCalculator.GetNextOccurrence(cron, tz, afterUtc, includeSkippedDstGaps: true)?.SlotUtc;

    [LoggerMessage(Level = LogLevel.Information, Message = "Schedule {ScheduleId} slot {SlotUtc} already claimed by concurrent instance.")]
    private static partial void LogDuplicateSlotSkipped(ILogger logger, Guid scheduleId, DateTime slotUtc);
}
