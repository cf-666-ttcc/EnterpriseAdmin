using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Modules.Jobs.Contracts;

namespace EnterpriseAdmin.Api.Modules.Schedules.Entities;

public enum ScheduleKind
{
    Cron = 0,
    OneShot = 1
}

public enum ScheduleStatus
{
    Active = 0,
    Paused = 1,
    Completed = 2,
    Expired = 3
}

public enum ScheduleRunTriggerType
{
    Scheduled = 0,
    Manual = 1,
    Retry = 2
}

public enum ScheduleRunStatus
{
    Pending = 0,
    Running = 1,
    Succeeded = 2,
    Failed = 3,
    Skipped = 4,
    Expired = 5
}

public sealed class JobSchedule : IVersionedEntity
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string JobType { get; set; } = string.Empty;
    public int PayloadVersion { get; set; } = 1;
    public string? PayloadJson { get; set; }
    public ScheduleKind ScheduleKind { get; set; } = ScheduleKind.Cron;
    public string? CronExpression { get; set; }
    public DateTime? OneShotAtUtc { get; set; }
    public string Timezone { get; set; } = "Asia/Shanghai";
    public Guid OwnerId { get; set; }
    public ScheduleExecutionIdentity ExecutionIdentity { get; set; } = ScheduleExecutionIdentity.Owner;
    public ScheduleOverlapPolicy OverlapPolicy { get; set; } = ScheduleOverlapPolicy.Skip;
    public ScheduleMisfirePolicy MisfirePolicy { get; set; } = ScheduleMisfirePolicy.Skip;
    public ScheduleStatus Status { get; set; } = ScheduleStatus.Active;
    public string? PauseReason { get; set; }
    public bool NeedsHandover { get; set; }
    public DateTime? NextRunAtUtc { get; set; }
    public DateTime? LastRunAtUtc { get; set; }
    public string? LastRunStatus { get; set; }
    public string SourceModuleKey { get; set; } = "schedules";
    public string? SourceResourceType { get; set; }
    public string? SourceResourceId { get; set; }
    public DateTime? ExpiresAtUtc { get; set; }
    [global::System.ComponentModel.DataAnnotations.ConcurrencyCheck]
    public Guid RowVersion { get; set; } = Guid.NewGuid();
    public Guid CreatedById { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }

    public string ConcurrencyErrorCode => "SCHEDULE_VERSION_CONFLICT";
    public string ConcurrencyErrorTitle => "计划配置已变更";
    public string ConcurrencyErrorDetail => "计划配置已被其他操作修改，请刷新后重试。";
}

public sealed class ScheduleRun
{
    public Guid Id { get; set; }
    public Guid ScheduleId { get; set; }
    public JobSchedule Schedule { get; set; } = null!;
    public ScheduleRunTriggerType TriggerType { get; set; } = ScheduleRunTriggerType.Scheduled;
    public DateTime? ScheduledAtUtc { get; set; }
    public string? RequestKey { get; set; }
    public Guid? RetryOfRunId { get; set; }
    public ScheduleRunStatus Status { get; set; } = ScheduleRunStatus.Pending;
    public string? SkipReason { get; set; }
    public Guid? JobId { get; set; }
    public int PayloadVersion { get; set; } = 1;
    public int Attempts { get; set; }
    public DateTime? StartedAtUtc { get; set; }
    public DateTime? FinishedAtUtc { get; set; }
    public string? ErrorMessage { get; set; }
    public Guid? TriggeredById { get; set; }
    public string? CorrelationId { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
}
