using EnterpriseAdmin.Api.Common.Errors;

namespace EnterpriseAdmin.Api.Modules.Monitoring.Entities;

public enum AlertIncidentStatus
{
    Active = 0,
    Acknowledged = 1,
    Resolved = 2
}

public static class AlertSeverities
{
    public const string Critical = "Critical";
    public const string Warning = "Warning";
    public const string Info = "Info";

    public static readonly IReadOnlySet<string> All =
        new HashSet<string>([Critical, Warning, Info], StringComparer.Ordinal);
}

public static class AlertComparisonOperators
{
    public const string GreaterThan = "gt";
    public const string GreaterThanOrEqual = "gte";
    public const string LessThan = "lt";
    public const string LessThanOrEqual = "lte";
    public const string Equal = "eq";

    public static readonly IReadOnlySet<string> All =
        new HashSet<string>([GreaterThan, GreaterThanOrEqual, LessThan, LessThanOrEqual, Equal], StringComparer.Ordinal);

    public static bool IsBreached(string op, decimal observed, decimal threshold) => op switch
    {
        GreaterThan => observed > threshold,
        GreaterThanOrEqual => observed >= threshold,
        LessThan => observed < threshold,
        LessThanOrEqual => observed <= threshold,
        Equal => observed == threshold,
        _ => false
    };

    public static string FormatExpression(string op, decimal threshold, string unit) => op switch
    {
        GreaterThan => $"> {threshold:0.####} {unit}".Trim(),
        GreaterThanOrEqual => $">= {threshold:0.####} {unit}".Trim(),
        LessThan => $"< {threshold:0.####} {unit}".Trim(),
        LessThanOrEqual => $"<= {threshold:0.####} {unit}".Trim(),
        Equal => $"= {threshold:0.####} {unit}".Trim(),
        _ => $"{op} {threshold:0.####} {unit}".Trim()
    };
}

public sealed class AlertRule : IVersionedEntity
{
    public Guid Id { get; set; }
    public string RuleKey { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string Scope { get; set; } = string.Empty;
    public string MetricKey { get; set; } = string.Empty;
    public string ComparisonOperator { get; set; } = AlertComparisonOperators.GreaterThanOrEqual;
    public string Unit { get; set; } = string.Empty;
    public decimal Threshold { get; set; }
    public int ConsecutiveBreachesRequired { get; set; } = 1;
    public int ObservationWindowSeconds { get; set; } = 300;
    public int MinSampleCount { get; set; }
    public string Severity { get; set; } = AlertSeverities.Warning;
    public bool IsEnabled { get; set; } = true;
    public bool IsThresholdConfirmed { get; set; }
    public string? StatusRangeNote { get; set; }
    public int ConsecutiveBreachCount { get; set; }
    public DateTime? LastEvaluatedAtUtc { get; set; }
    public DateTime? LastEvaluatedSampleAtUtc { get; set; }
    public Guid RowVersion { get; set; } = Guid.NewGuid();
    public DateTime CreatedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
    public Guid? UpdatedById { get; set; }

    public string ConcurrencyErrorCode => "ALERT_RULE_VERSION_CONFLICT";
    public string ConcurrencyErrorTitle => "告警规则已被其他管理员更新，请刷新后重试";
    public string ConcurrencyErrorDetail => "提交的告警规则版本已过期，请重新加载最新配置后再保存。";
}

public sealed class AlertIncident : IVersionedEntity
{
    public Guid Id { get; set; }
    public Guid RuleId { get; set; }
    public AlertRule? Rule { get; set; }
    public string RuleKey { get; set; } = string.Empty;
    public string RuleName { get; set; } = string.Empty;
    public string Scope { get; set; } = string.Empty;
    public string MetricKey { get; set; } = string.Empty;
    public string Unit { get; set; } = string.Empty;
    public string Severity { get; set; } = AlertSeverities.Warning;
    public AlertIncidentStatus Status { get; set; } = AlertIncidentStatus.Active;
    public string DataSource { get; set; } = string.Empty;
    public DateTime TriggeredAtUtc { get; set; }
    public string TriggerReason { get; set; } = string.Empty;
    public decimal? TriggerValue { get; set; }
    public decimal ThresholdSnapshot { get; set; }
    public string ComparisonOperatorSnapshot { get; set; } = AlertComparisonOperators.GreaterThanOrEqual;
    public DateTime LastSampleAtUtc { get; set; }
    public DateTime LastObservedAtUtc { get; set; }
    public decimal? LastObservedValue { get; set; }
    public long? SampleCount { get; set; }
    public Guid? AcknowledgedById { get; set; }
    public string? AcknowledgedByName { get; set; }
    public DateTime? AcknowledgedAtUtc { get; set; }
    public string? AcknowledgeNote { get; set; }
    public DateTime? ResolvedAtUtc { get; set; }
    public string? ResolvedReason { get; set; }
    public string? CorrelationTraceId { get; set; }
    public string? RelatedResourceType { get; set; }
    public string? RelatedResourceId { get; set; }
    public string? RelatedJobType { get; set; }
    public Guid RowVersion { get; set; } = Guid.NewGuid();
    public DateTime CreatedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }

    public string ConcurrencyErrorCode => "ALERT_INCIDENT_VERSION_CONFLICT";
    public string ConcurrencyErrorTitle => "告警状态已被其他操作更新，请刷新后重试";
    public string ConcurrencyErrorDetail => "该告警事件的版本已发生变化，请刷新详情后重新操作。";
}
