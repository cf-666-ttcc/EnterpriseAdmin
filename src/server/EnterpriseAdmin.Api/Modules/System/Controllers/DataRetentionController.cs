using EnterpriseAdmin.Api.Common.Modules;
using EnterpriseAdmin.Api.Common.Security;
using EnterpriseAdmin.Api.Modules.System.Dtos;
using EnterpriseAdmin.Api.Modules.System.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace EnterpriseAdmin.Api.Modules.System.Controllers;

[ApiController]
[Asp.Versioning.ApiVersion(1.0)]
[Route("api/v{version:apiVersion}/system/retention")]
[Authorize]
[ModuleOwner("system")]
public sealed class DataRetentionController(DataRetentionService retentionService) : ControllerBase
{
    [HttpPost("preview")]
    [RequirePermission(SystemModule.SettingsManage)]
    public async Task<ActionResult<RetentionPreviewDto>> Preview(CancellationToken ct) =>
        Ok(await retentionService.PreviewAsync(User.GetRequiredUserId(), ct));
}
