using System.ComponentModel.DataAnnotations;

namespace EnterpriseAdmin.Api.Modules.Schedules.Configuration;

public sealed class SchedulerOptions
{
    public const string SectionName = "Scheduler";

    [Range(1, 300)]
    public int PollIntervalSeconds { get; set; } = 10;

    [Range(1, 3600)]
    public int MisfireGraceSeconds { get; set; } = 60;

    [Range(1, 200)]
    public int MaxBatchPerScan { get; set; } = 50;
}
