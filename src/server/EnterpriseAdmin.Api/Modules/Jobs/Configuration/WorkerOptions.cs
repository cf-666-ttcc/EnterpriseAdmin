using System.ComponentModel.DataAnnotations;

namespace EnterpriseAdmin.Api.Modules.Jobs.Configuration;

public sealed class WorkerOptions
{
    [Range(1, 16)] public int FastLaneConcurrency { get; set; } = 2;
    [Range(1, 8)] public int HeavyLaneConcurrency { get; set; } = 1;
    [Range(2, 3600)] public int LeaseDurationSeconds { get; set; } = 120;
    [Range(1, 1800)] public int HeartbeatIntervalSeconds { get; set; } = 30;
    [Range(1, 300)] public int ShutdownDrainSeconds { get; set; } = 20;
}

public sealed class RetentionOptions
{
    internal List<string> RegisteredJobTypes { get; } = [];
    [Range(1, 36500)] public int AuditKeepDays { get; set; } = 365;
    [Range(1, 36500)] public int SucceededJobsKeepDays { get; set; } = 30;
    [Range(1, 36500)] public int ReadNotificationsKeepDays { get; set; } = 90;
}
