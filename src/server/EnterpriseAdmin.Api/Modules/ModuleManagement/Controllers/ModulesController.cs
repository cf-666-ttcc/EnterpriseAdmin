using EnterpriseAdmin.Api.Common.Modules;
using EnterpriseAdmin.Api.Common.Security;
using EnterpriseAdmin.Api.Modules.ModuleManagement.Dtos;
using EnterpriseAdmin.Api.Modules.ModuleManagement.Services;
using EnterpriseAdmin.Api.Modules.System;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace EnterpriseAdmin.Api.Modules.ModuleManagement.Controllers;

[ApiController]
[Asp.Versioning.ApiVersion(1.0)]
[Route("api/v{version:apiVersion}/modules")]
[Authorize]
[ModuleOwner("system")]
public sealed class ModulesController(ModuleStateService service) : ControllerBase
{
    [HttpGet]
    [RequirePermission(SystemModule.ModulesRead)]
    public async Task<ActionResult<IReadOnlyList<ModuleStatusDto>>> List(CancellationToken ct) =>
        Ok(await service.ListAsync(User.GetRequiredUserId(), ct));

    [HttpPost("{key}/preview")]
    [RequirePermission(SystemModule.ModulesManage)]
    public async Task<ActionResult<ModuleStateChangePreviewDto>> Preview(
        string key,
        [FromBody] PreviewModuleStateRequest? request,
        CancellationToken ct) =>
        Ok(await service.PreviewAsync(new PreviewModuleStateCommand(User.GetRequiredUserId(), key, request), ct));

    [HttpPut("{key}/state")]
    [RequirePermission(SystemModule.ModulesManage)]
    public async Task<ActionResult<ModuleStatusDto>> UpdateState(
        string key,
        [FromBody] UpdateModuleStateRequest? request,
        CancellationToken ct) =>
        Ok(await service.UpdateStateAsync(new UpdateModuleStateCommand(
            User.GetRequiredUserId(), key, request, HttpContext.TraceIdentifier), ct));
}
