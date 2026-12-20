using EnterpriseAdmin.Api.Common.Modules;
using EnterpriseAdmin.Api.Common.Security;
using EnterpriseAdmin.Api.Common.Models;
using EnterpriseAdmin.Api.Modules.Assets.Dtos;
using EnterpriseAdmin.Api.Modules.Assets.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace EnterpriseAdmin.Api.Modules.Assets.Controllers;

[ApiController]
[Asp.Versioning.ApiVersion(1.0)]
[Route("api/v{version:apiVersion}/assets")]
[Authorize]
[ModuleOwner("assets")]
public sealed class AssetsController(AssetService service) : ControllerBase
{
    [HttpGet]
    [RequirePermission(AssetsModule.Read)]
    public async Task<ActionResult<PagedResult<AssetSummaryDto>>> List(
        [FromQuery] AssetListFilters filters,
        CancellationToken ct = default)
    {
        return Ok(await service.ListAsync(new AssetListQuery(
            User.GetRequiredUserId(), filters.Keyword, filters.IsActive, filters.Page, filters.PageSize), ct));
    }

    [HttpGet("{id:guid}")]
    [RequirePermission(AssetsModule.Read)]
    public async Task<ActionResult<AssetDetailDto>> GetById(Guid id, CancellationToken ct)
    {
        return Ok(await service.GetByIdAsync(new AssetLookupQuery(User.GetRequiredUserId(), id), ct));
    }

    [HttpPost]
    [RequirePermission(AssetsModule.Manage)]
    public async Task<ActionResult<AssetDetailDto>> Create([FromBody] CreateAssetRequest request, CancellationToken ct)
    {
        var dto = await service.CreateAsync(
            new CreateAssetCommand(User.GetRequiredUserId(), HttpContext.TraceIdentifier, request), ct);
        return CreatedAtAction(nameof(GetById), new { id = dto.Id }, dto);
    }

    [HttpPut("{id:guid}")]
    [RequirePermission(AssetsModule.Manage)]
    public async Task<ActionResult<AssetDetailDto>> Update(Guid id, [FromBody] UpdateAssetRequest request, CancellationToken ct)
    {
        return Ok(await service.UpdateAsync(
            new UpdateAssetCommand(User.GetRequiredUserId(), HttpContext.TraceIdentifier, id, request), ct));
    }

    [HttpPost("{id:guid}/deactivate")]
    [RequirePermission(AssetsModule.Manage)]
    public async Task<ActionResult<AssetDetailDto>> Deactivate(Guid id, [FromBody] DeactivateAssetRequest request, CancellationToken ct)
    {
        return Ok(await service.DeactivateAsync(
            new DeactivateAssetCommand(User.GetRequiredUserId(), HttpContext.TraceIdentifier, id, request), ct));
    }

    [HttpDelete("{id:guid}")]
    [RequirePermission(AssetsModule.Manage)]
    public async Task<IActionResult> Delete(Guid id, [FromQuery] string? rowVersion, CancellationToken ct)
    {
        await service.DeleteAsync(new DeleteAssetCommand(
            User.GetRequiredUserId(), HttpContext.TraceIdentifier, id, rowVersion), ct);
        return NoContent();
    }
}
