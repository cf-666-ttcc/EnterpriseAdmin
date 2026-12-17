using EnterpriseAdmin.Api.Common.Models;
using EnterpriseAdmin.Api.Common.Modules;
using EnterpriseAdmin.Api.Common.Security;
using EnterpriseAdmin.Api.Modules.Organization.Dtos;
using EnterpriseAdmin.Api.Modules.Organization.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace EnterpriseAdmin.Api.Modules.Organization.Controllers;

[ApiController]
[Asp.Versioning.ApiVersion(1.0)]
[Route("api/v{version:apiVersion}/positions")]
[Authorize]
[ModuleOwner("organization")]
public sealed class PositionsController(PositionService service) : ControllerBase
{
    [HttpGet]
    [RequirePermission(OrganizationModule.PositionsRead)]
    public async Task<ActionResult<PagedResult<PositionDto>>> List(
        [FromQuery] int? page,
        [FromQuery] int? pageSize,
        [FromQuery] Guid? departmentId,
        [FromQuery] bool? isActive,
        [FromQuery] string? keyword,
        [FromQuery] string? sortBy,
        [FromQuery] string? sortDir,
        [FromQuery] string? category = null,
        [FromQuery] DateTime? createdFromUtc = null,
        [FromQuery] DateTime? createdToUtc = null,
        CancellationToken ct = default)
    {
        return Ok(await service.ListAsync(
            User.GetRequiredUserId(),
            page,
            pageSize,
            departmentId,
            isActive,
            keyword,
            sortBy,
            sortDir,
            ct,
            category,
            createdFromUtc,
            createdToUtc));
    }

    [HttpGet("{id:guid}")]
    [RequirePermission(OrganizationModule.PositionsRead)]
    public async Task<ActionResult<PositionDto>> GetById(Guid id, CancellationToken ct)
    {
        return Ok(await service.GetByIdAsync(User.GetRequiredUserId(), id, ct));
    }

    [HttpPost]
    [RequirePermission(OrganizationModule.PositionsManage)]
    public async Task<ActionResult<PositionDto>> Create([FromBody] CreatePositionRequest request, CancellationToken ct)
    {
        var dto = await service.CreateAsync(User.GetRequiredUserId(), HttpContext.TraceIdentifier, request, ct);
        return Created($"/api/v1/positions/{dto.Id}", dto);
    }

    [HttpPatch("{id:guid}")]
    [RequirePermission(OrganizationModule.PositionsManage)]
    public async Task<ActionResult<PositionDto>> Update(Guid id, [FromBody] UpdatePositionRequest request, CancellationToken ct)
    {
        return Ok(await service.UpdateAsync(User.GetRequiredUserId(), HttpContext.TraceIdentifier, id, request, ct));
    }
}
