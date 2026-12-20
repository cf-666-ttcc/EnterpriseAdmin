using EnterpriseAdmin.Api.Modules.Monitoring.Dtos;

namespace EnterpriseAdmin.Api.Modules.Monitoring.Services;

public sealed record AlertEvaluationCommand(DateTime SampledAtUtc, string TraceId);

public sealed record AcknowledgeAlertCommand(
    Guid AlertId,
    AcknowledgeAlertRequest Request,
    Guid ActorId,
    string TraceId);

public sealed record UpdateAlertRuleCommand(
    Guid RuleId,
    UpdateAlertRuleRequest Request,
    Guid ActorId,
    string TraceId);
