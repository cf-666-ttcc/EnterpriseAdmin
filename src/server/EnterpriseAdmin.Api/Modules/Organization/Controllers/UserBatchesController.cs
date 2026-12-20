using EnterpriseAdmin.Api.Common.Modules;
using EnterpriseAdmin.Api.Modules.Organization.Dtos;
using EnterpriseAdmin.Api.Common.Security;
using EnterpriseAdmin.Api.Modules.Organization.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace EnterpriseAdmin.Api.Modules.Organization.Controllers;

[ApiController]
[Asp.Versioning.ApiVersion(1.0)]
[Route("api/v{version:apiVersion}/users/batches")]
[Authorize]
[ModuleOwner("organization")]
public sealed class UserBatchesController(UserWriteService users) : ControllerBase
{
    [HttpPost("preview")]
    [RequirePermission(OrganizationModule.UsersManage)]
    public Task<UserBatchPreview> Preview(UserBatchInput input, CancellationToken ct) =>
        users.PreviewBatchAsync(new PreviewUserBatchCommand(User.GetRequiredUserId(), input), ct);

    [HttpPost("{id:guid}/confirm")]
    [RequirePermission(OrganizationModule.UsersManage)]
    public async Task<IActionResult> Confirm(Guid id, CancellationToken ct)
    {
        await users.ConfirmBatchAsync(
            new ConfirmUserBatchCommand(User.GetRequiredUserId(), id, HttpContext.TraceIdentifier), ct);
        return NoContent();
    }
}
