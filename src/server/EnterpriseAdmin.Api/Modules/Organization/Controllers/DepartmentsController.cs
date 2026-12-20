using EnterpriseAdmin.Api.Common.Modules;
using EnterpriseAdmin.Api.Common.Security;
using EnterpriseAdmin.Api.Modules.Organization.Dtos;
using EnterpriseAdmin.Api.Modules.Organization.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace EnterpriseAdmin.Api.Modules.Organization.Controllers;

[ApiController]
[Asp.Versioning.ApiVersion(1.0)]
[Route("api/v{version:apiVersion}/departments")]
[Authorize]
[ModuleOwner("organization")]
public sealed class DepartmentsController(DepartmentService service) : ControllerBase
{
    [HttpGet("tree")]
    [RequirePermission(OrganizationModule.DepartmentsRead)]
    public async Task<ActionResult<IReadOnlyList<DepartmentNodeDto>>> GetTree(CancellationToken ct)
    {
        return Ok(await service.GetTreeAsync(User.GetRequiredUserId(), ct));
    }

    [HttpPost]
    [RequirePermission(OrganizationModule.DepartmentsManage)]
    public async Task<ActionResult<DepartmentNodeDto>> Create([FromBody] CreateDepartmentRequest request, CancellationToken ct)
    {
        var dto = await service.CreateAsync(
            new CreateDepartmentCommand(User.GetRequiredUserId(), HttpContext.TraceIdentifier, request), ct);
        return Created($"/api/v1/departments/{dto.Id}", dto);
    }

    [HttpPatch("{id:guid}")]
    [RequirePermission(OrganizationModule.DepartmentsManage)]
    public async Task<ActionResult<DepartmentNodeDto>> Update(Guid id, [FromBody] UpdateDepartmentRequest request, CancellationToken ct)
    {
        return Ok(await service.UpdateAsync(
            new UpdateDepartmentCommand(User.GetRequiredUserId(), HttpContext.TraceIdentifier, id, request), ct));
    }
}
