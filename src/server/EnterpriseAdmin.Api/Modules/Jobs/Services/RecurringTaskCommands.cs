using EnterpriseAdmin.Api.Modules.Jobs.Controllers;

namespace EnterpriseAdmin.Api.Modules.Jobs.Services;

public sealed record CreateRecurringTaskCommand(
    CreateRecurringTaskRequest Request,
    Guid ActorId,
    string TraceId);

public sealed record UpdateRecurringTaskCommand(
    Guid TaskId,
    UpdateRecurringTaskRequest Request,
    Guid ActorId,
    string TraceId);

public sealed record ToggleRecurringTaskCommand(
    Guid TaskId,
    bool IsEnabled,
    Guid ActorId,
    string TraceId);

public sealed record RecurringTaskActionCommand(Guid TaskId, Guid ActorId, string TraceId);
