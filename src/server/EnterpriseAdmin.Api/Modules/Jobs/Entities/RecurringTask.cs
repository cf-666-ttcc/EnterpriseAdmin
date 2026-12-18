namespace EnterpriseAdmin.Api.Modules.Jobs.Entities;

public sealed class RecurringTask
{
    public Guid Id { get; set; }
    public string TaskKey { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string TemplateKey { get; set; } = string.Empty;
    public string CronExpression { get; set; } = string.Empty;
    public string Timezone { get; set; } = "Asia/Shanghai";
    public string? PayloadJson { get; set; }
    public bool IsEnabled { get; set; } = true;
    public bool IsBuiltIn { get; set; }
    public Guid? CreatedById { get; set; }
    public DateTime? LastTriggeredAtUtc { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
}
