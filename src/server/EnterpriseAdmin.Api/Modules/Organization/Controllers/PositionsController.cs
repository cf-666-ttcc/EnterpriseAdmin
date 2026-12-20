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
        [FromQuery] PositionListFilters filters,
        CancellationToken ct = default)
    {
        return Ok(await service.ListAsync(new PositionListCommand(User.GetRequiredUserId(), filters), ct));
    }

    [HttpGet("{id:guid}")]
    [RequirePermission(OrganizationModule.PositionsRead)]
    public async Task<ActionResult<PositionDto>> GetById(Guid id, CancellationToken ct)
    {
        return Ok(await service.GetByIdAsync(new PositionLookupQuery(User.GetRequiredUserId(), id), ct));
    }

    [HttpPost]
    [RequirePermission(OrganizationModule.PositionsManage)]
    public async Task<ActionResult<PositionDto>> Create([FromBody] CreatePositionRequest request, CancellationToken ct)
    {
        var dto = await service.CreateAsync(
            new CreatePositionCommand(User.GetRequiredUserId(), HttpContext.TraceIdentifier, request), ct);
        return Created($"/api/v1/positions/{dto.Id}", dto);
    }

    [HttpPatch("{id:guid}")]
    [RequirePermission(OrganizationModule.PositionsManage)]
    public async Task<ActionResult<PositionDto>> Update(Guid id, [FromBody] UpdatePositionRequest request, CancellationToken ct)
    {
        return Ok(await service.UpdateAsync(
            new UpdatePositionCommand(User.GetRequiredUserId(), HttpContext.TraceIdentifier, id, request), ct));
    }
}
