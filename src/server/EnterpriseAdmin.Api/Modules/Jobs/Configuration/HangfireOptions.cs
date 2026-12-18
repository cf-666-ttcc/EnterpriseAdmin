using System.ComponentModel.DataAnnotations;

namespace EnterpriseAdmin.Api.Modules.Jobs.Configuration;

public sealed class HangfireOptions : IValidatableObject
{
    public const string SectionName = "Hangfire";

    [Required]
    public string Storage { get; set; } = "PostgreSql";

    [Required]
    public string SchemaName { get; set; } = "hangfire";

    [Range(1, 32)]
    public int WorkerCount { get; set; } = 4;

    public string[] Queues { get; set; } = [];

    [Required]
    public string DashboardPath { get; set; } = "/hangfire";

    public bool EnableServer { get; set; } = true;

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (!string.Equals(Storage, "PostgreSql", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(Storage, "InMemory", StringComparison.OrdinalIgnoreCase))
        {
            yield return new ValidationResult(
                $"Hangfire:Storage must be 'PostgreSql' or 'InMemory', got '{Storage}'.",
                [nameof(Storage)]);
        }

        if (!DashboardPath.StartsWith('/'))
        {
            yield return new ValidationResult(
                $"Hangfire:DashboardPath must start with '/', got '{DashboardPath}'.",
                [nameof(DashboardPath)]);
        }
    }
}

public sealed class RetentionOptions
{
    [Range(1, 36500)] public int AuditKeepDays { get; set; } = 365;
    [Range(1, 36500)] public int SucceededJobsKeepDays { get; set; } = 30;
    [Range(1, 36500)] public int ReadNotificationsKeepDays { get; set; } = 90;
}
