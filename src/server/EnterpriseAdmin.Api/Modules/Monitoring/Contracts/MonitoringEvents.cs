using EnterpriseAdmin.Api.Common.IntegrationEvents;

namespace EnterpriseAdmin.Api.Modules.Monitoring.Contracts;

/// <summary>
/// Integration event published via CAP Outbox whenever F12 Monitoring creates a new open AlertIncident.
/// Consumed asynchronously by optional modules (such as Agents proactive alert diagnosis) without creating circular dependencies.
/// </summary>
public sealed record AlertIncidentTriggered(
    Guid AlertIncidentId,
    string RuleKey,
    string RuleName,
    string Scope,
    string Severity,
    string? TraceId,
    DateTime TriggeredAtUtc) : IIntegrationEvent
{
    public const string EventType = "monitoring.alert.triggered";
    public static string EventName => EventType;
}
