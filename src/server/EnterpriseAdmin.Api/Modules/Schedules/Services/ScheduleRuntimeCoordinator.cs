using EnterpriseAdmin.Api.Common.Modules;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Audit.Services;
using EnterpriseAdmin.Api.Modules.Jobs.Contracts;
using EnterpriseAdmin.Api.Modules.Jobs.Entities;
using EnterpriseAdmin.Api.Modules.Organization.Contracts;
using EnterpriseAdmin.Api.Modules.Schedules.Domain;
using EnterpriseAdmin.Api.Modules.Schedules.Entities;
using EnterpriseAdmin.Api.Modules.System.Contracts;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.Api.Modules.Schedules.Services;

internal sealed class ScheduleRuntimeCoordinator(
    AppDbContext db,
    IInbox inbox,
    IAuditWriter audit,
    TimeProvider clock,
    IModuleStateProvider? moduleStates = null)
    : IScheduleRegistrar, IScheduleRunLifecycle, IUserDeactivationHook
{
    public async Task<bool> IsAvailableAsync(CancellationToken ct) =>
        moduleStates is null || await moduleStates.IsEnabledAsync(SchedulesModule.ModuleKey, ct);

    public Task<Guid> StageOneShotScheduleAsync(AppDbContext context, OneShotScheduleRequest request, CancellationToken ct)
    {
        var tz = CronScheduleCalculator.ResolveTimeZone(request.Timezone);
        var now = clock.GetUtcNow().UtcDateTime;
        var runAtUtc = DateTime.SpecifyKind(request.RunAtUtc, DateTimeKind.Utc);
        var schedule = new JobSchedule
        {
            Id = Guid.CreateVersion7(),
            Name = request.Name.Length > 160 ? request.Name[..160] : request.Name,
            JobType = request.JobType,
            PayloadVersion = request.PayloadVersion,
            PayloadJson = request.PayloadJson,
            ScheduleKind = ScheduleKind.OneShot,
            OneShotAtUtc = runAtUtc,
            Timezone = tz.Id,
            OwnerId = request.OwnerId,
            ExecutionIdentity = ScheduleExecutionIdentity.Owner,
            OverlapPolicy = ScheduleOverlapPolicy.Skip,
            MisfirePolicy = ScheduleMisfirePolicy.Expire,
            Status = ScheduleStatus.Active,
            NextRunAtUtc = runAtUtc,
            SourceModuleKey = request.SourceModuleKey,
            SourceResourceType = request.SourceResourceType,
            SourceResourceId = request.SourceResourceId,
            ExpiresAtUtc = request.ExpiresAtUtc.HasValue ? DateTime.SpecifyKind(request.ExpiresAtUtc.Value, DateTimeKind.Utc) : null,
            RowVersion = Guid.NewGuid(),
            CreatedById = request.CreatedById,
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        };
        context.Set<JobSchedule>().Add(schedule);
        return Task.FromResult(schedule.Id);
    }

    public async Task CancelBySourceAsync(AppDbContext context, string resourceType, string resourceId, string reason, CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var schedules = await context.Set<JobSchedule>()
            .Where(s => s.SourceResourceType == resourceType
                && s.SourceResourceId == resourceId
                && s.Status == ScheduleStatus.Active)
            .ToListAsync(ct);
        foreach (var schedule in schedules)
        {
            schedule.Status = ScheduleStatus.Paused;
            schedule.PauseReason = reason;
            schedule.NextRunAtUtc = null;
            schedule.UpdatedAtUtc = now;
        }
    }

    public async Task OnJobClaimedAsync(AppDbContext context, BackgroundJob job, DateTime utcNow, CancellationToken ct)
    {
        if (!job.ScheduleRunId.HasValue) return;
        await context.Set<ScheduleRun>()
            .Where(r => r.Id == job.ScheduleRunId.Value)
            .ExecuteUpdateAsync(s => s
                .SetProperty(r => r.Status, ScheduleRunStatus.Running)
                .SetProperty(r => r.Attempts, job.Attempts)
                .SetProperty(r => r.StartedAtUtc, r => r.StartedAtUtc ?? utcNow)
                .SetProperty(r => r.UpdatedAtUtc, utcNow), ct);
    }

    public async Task OnJobFinishedAsync(AppDbContext context, BackgroundJob job, bool succeeded, string? errorMessage, DateTime utcNow, CancellationToken ct)
    {
        if (!job.ScheduleRunId.HasValue) return;
        var run = await context.Set<ScheduleRun>()
            .Include(r => r.Schedule)
            .FirstOrDefaultAsync(r => r.Id == job.ScheduleRunId.Value, ct);
        if (run is null) return;

        var terminal = succeeded || job.Status == BackgroundJobStatus.Failed;
        run.Attempts = job.Attempts;
        run.UpdatedAtUtc = utcNow;
        if (succeeded)
        {
            run.Status = ScheduleRunStatus.Succeeded;
            run.ErrorMessage = null;
            run.FinishedAtUtc = utcNow;
            run.Schedule.LastRunStatus = nameof(ScheduleRunStatus.Succeeded);
        }
        else if (terminal)
        {
            run.Status = ScheduleRunStatus.Failed;
            run.ErrorMessage = errorMessage is { Length: > 950 } ? errorMessage[..950] : errorMessage;
            run.FinishedAtUtc = utcNow;
            run.Schedule.LastRunStatus = nameof(ScheduleRunStatus.Failed);
            inbox.Stage(
                run.Schedule.OwnerId,
                new NotificationMessage("schedule.runFailed", new() { ["name"] = run.Schedule.Name }),
                "/operations/schedules",
                $"schedule-run-failed:{run.Id:N}",
                utcNow);
        }
        else
        {
            // Transient retry scheduled back into Pending
            run.Status = ScheduleRunStatus.Pending;
            run.ErrorMessage = errorMessage is { Length: > 950 } ? errorMessage[..950] : errorMessage;
        }
    }

    public Task<int> CountActiveSchedulesForModuleAsync(AppDbContext context, string moduleKey, CancellationToken ct)
    {
        var isSchedulerModule = string.Equals(moduleKey, SchedulesModule.ModuleKey, StringComparison.Ordinal);
        return context.Set<JobSchedule>().AsNoTracking()
            .CountAsync(s => s.Status == ScheduleStatus.Active
                && (isSchedulerModule || s.SourceModuleKey == moduleKey), ct);
    }

    public async Task PauseSchedulesForModuleAsync(AppDbContext context, string moduleKey, string reason, DateTime utcNow, CancellationToken ct)
    {
        var isSchedulerModule = string.Equals(moduleKey, SchedulesModule.ModuleKey, StringComparison.Ordinal);
        var schedules = await context.Set<JobSchedule>()
            .Where(s => s.Status == ScheduleStatus.Active
                && (isSchedulerModule || s.SourceModuleKey == moduleKey))
            .ToListAsync(ct);
        foreach (var schedule in schedules)
        {
            schedule.Status = ScheduleStatus.Paused;
            schedule.PauseReason = reason;
            schedule.NextRunAtUtc = null;
            schedule.UpdatedAtUtc = utcNow;
        }
    }

    public async Task OnUserDisabledAsync(
        Guid targetUserId,
        Guid actorId,
        string actorName,
        string traceId,
        DateTime utcNow,
        CancellationToken ct)
    {
        var schedules = await db.Set<JobSchedule>()
            .Where(s => s.OwnerId == targetUserId
                && s.ExecutionIdentity == ScheduleExecutionIdentity.Owner
                && (s.Status == ScheduleStatus.Active || (s.Status == ScheduleStatus.Paused && !s.NeedsHandover)))
            .ToListAsync(ct);
        foreach (var schedule in schedules)
        {
            schedule.Status = ScheduleStatus.Paused;
            schedule.PauseReason = "OWNER_DEACTIVATED";
            schedule.NeedsHandover = true;
            schedule.UpdatedAtUtc = utcNow;
            audit.Stage(actorId, actorName, "schedules.auto_pause_owner_deactivated", "JobSchedule", schedule.Id.ToString(), "Success", traceId,
                new Dictionary<string, object?> { ["scheduleId"] = schedule.Id, ["targetUserId"] = targetUserId, ["reason"] = "OWNER_DEACTIVATED" });
        }
    }
}
