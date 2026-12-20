using EnterpriseAdmin.Api.Common.Modules;
using EnterpriseAdmin.Api.Common.Security;
using EnterpriseAdmin.Api.Modules.Permissions.Dtos;
using EnterpriseAdmin.Api.Modules.Permissions.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace EnterpriseAdmin.Api.Modules.Permissions.Controllers;

[ApiController]
[Asp.Versioning.ApiVersion(1.0)]
[Route("api/v{version:apiVersion}/menus")]
[Authorize]
[ModuleOwner("permissions")]
public sealed class MenusController(MenuService service) : ControllerBase
{
    [HttpGet("tree")]
    [RequirePermission(PermissionsModule.MenusRead, PermissionsModule.RolesRead)]
    public async Task<ActionResult<IReadOnlyList<MenuTreeNodeDto>>> GetTree(CancellationToken ct)
    {
        return Ok(await service.GetTreeAsync(User.GetRequiredUserId(), ct));
    }

    [HttpPost]
    [RequirePermission(PermissionsModule.MenusManage)]
    public async Task<ActionResult<MenuTreeNodeDto>> Create([FromBody] CreateMenuRequest request, CancellationToken ct)
    {
        var dto = await service.CreateAsync(
            new CreateMenuCommand(User.GetRequiredUserId(), HttpContext.TraceIdentifier, request), ct);
        return Created($"/api/v1/menus/{dto.Id}", dto);
    }

    [HttpPatch("{id:guid}")]
    [RequirePermission(PermissionsModule.MenusManage)]
    public async Task<ActionResult<MenuTreeNodeDto>> Update(Guid id, [FromBody] UpdateMenuRequest request, CancellationToken ct)
    {
        return Ok(await service.UpdateAsync(
            new UpdateMenuCommand(User.GetRequiredUserId(), HttpContext.TraceIdentifier, id, request), ct));
    }

    [HttpDelete("{id:guid}")]
    [RequirePermission(PermissionsModule.MenusManage)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        await service.DeleteAsync(new DeleteMenuCommand(
            User.GetRequiredUserId(), HttpContext.TraceIdentifier, id), ct);
        return NoContent();
    }
}
