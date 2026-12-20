using EnterpriseAdmin.Api.Modules.ModuleManagement.Dtos;

namespace EnterpriseAdmin.Api.Modules.ModuleManagement.Services;

public sealed record PreviewModuleStateCommand(
    Guid UserId,
    string ModuleKey,
    PreviewModuleStateRequest? Request);

public sealed record UpdateModuleStateCommand(
    Guid UserId,
    string ModuleKey,
    UpdateModuleStateRequest? Request,
    string TraceId);
