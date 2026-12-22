using System.ComponentModel;

namespace EnterpriseAdmin.Agents.Diagnostics;

/// <summary>
/// Structured JSON-schema output contract produced by the proactive read-only Alert Diagnosis Agent.
/// </summary>
public sealed record OpsAlertDiagnosisReport(
    [property: Description("Concise executive summary of the alert diagnosis (1-3 sentences, Chinese preferred).")]
    string Summary,
    [property: Description("Most probable root cause backed by observed metrics, audit logs, jobs, or cache signals.")]
    string ProbableRootCause,
    [property: Description("Confidence level: High, Medium, or Low.")]
    string Confidence,
    [property: Description("Impact assessment describing affected services or users without speculation.")]
    string ImpactAssessment,
    [property: Description("Concrete evidence items observed via diagnostic tools (metric values, timestamps, job errors, audit actions).")]
    IReadOnlyList<string> EvidenceItems,
    [property: Description("Prioritized, actionable remediation steps for operators.")]
    IReadOnlyList<string> RecommendedActions,
    [property: Description("Correlated TraceIds discovered during diagnosis, if any.")]
    IReadOnlyList<string> RelatedTraceIds);
