using EnterpriseAdmin.Api.Common.Modules;
using EnterpriseAdmin.Api.Common.Security;
using EnterpriseAdmin.Api.Modules.System.Dtos;
using EnterpriseAdmin.Api.Modules.System.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace EnterpriseAdmin.Api.Modules.System.Controllers;

[ApiController]
[Asp.Versioning.ApiVersion(1.0)]
[Route("api/v{version:apiVersion}/dictionaries")]
[Authorize]
[ModuleOwner("system")]
public sealed class DictionariesController(DictionaryService service) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<DictionaryTypeDto>>> List(CancellationToken ct)
    {
        return Ok(await service.ListAsync(ct));
    }

    [HttpGet("{code}")]
    public async Task<ActionResult<DictionaryTypeDto>> GetByCode(string code, [FromQuery] bool includeInactive = false, CancellationToken ct = default)
    {
        return Ok(await service.GetByCodeAsync(new DictionaryLookupQuery(code, includeInactive), ct));
    }

    [HttpPost]
    [RequirePermission(SystemModule.DictionariesManage)]
    public async Task<ActionResult<DictionaryTypeDto>> Create([FromBody] CreateDictionaryRequest request, CancellationToken ct)
    {
        var dto = await service.CreateAsync(
            new CreateDictionaryCommand(User.GetRequiredUserId(), HttpContext.TraceIdentifier, request), ct);
        return Created($"/api/v1/dictionaries/{dto.Code}", dto);
    }

    [HttpPost("{code}/items")]
    [RequirePermission(SystemModule.DictionariesManage)]
    public async Task<ActionResult<DictionaryItemDto>> AddItem(string code, [FromBody] CreateDictionaryItemRequest request, CancellationToken ct)
    {
        var dto = await service.AddItemAsync(
            new AddDictionaryItemCommand(User.GetRequiredUserId(), HttpContext.TraceIdentifier, code, request), ct);
        return Created($"/api/v1/dictionaries/{code}/items/{dto.Id}", dto);
    }

    [HttpPatch("{code}/items/{itemId:guid}")]
    [RequirePermission(SystemModule.DictionariesManage)]
    public async Task<ActionResult<DictionaryItemDto>> UpdateItem(
        string code, Guid itemId, [FromBody] UpdateDictionaryItemRequest request, CancellationToken ct)
    {
        return Ok(await service.UpdateItemAsync(new UpdateDictionaryItemCommand(
            User.GetRequiredUserId(), HttpContext.TraceIdentifier, code, itemId, request), ct));
    }

    [HttpGet("{code}/items/{itemId:guid}/references")]
    [RequirePermission(SystemModule.DictionariesManage)]
    public async Task<ActionResult<DictionaryItemReferencesDto>> GetItemReferences(
        string code, Guid itemId, CancellationToken ct)
    {
        return Ok(await service.GetItemReferencesAsync(
            new DictionaryItemReferencesQuery(User.GetRequiredUserId(), code, itemId), ct));
    }
}
