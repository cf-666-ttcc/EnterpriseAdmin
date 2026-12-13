using System.ComponentModel.DataAnnotations;
using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Common.Security;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Audit.Services;
using EnterpriseAdmin.Api.Modules.Permissions;
using EnterpriseAdmin.Api.Modules.Permissions.Services;
using EnterpriseAdmin.Api.Modules.System.Entities;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.Api.Modules.System.Controllers;

public sealed record DictionaryItemDto(Guid Id, string Value, string Label, int SortOrder, bool IsActive);
public sealed record DictionaryTypeDto(Guid Id, string Code, string Name, string? Description, bool IsActive, IReadOnlyList<DictionaryItemDto> Items);

public sealed record CreateDictionaryRequest(
    [Required] [MaxLength(64)] string Code,
    [Required] [MaxLength(100)] string Name,
    [MaxLength(300)] string? Description);

public sealed record CreateDictionaryItemRequest(
    [Required] [MaxLength(64)] string Value,
    [Required] [MaxLength(100)] string Label,
    int SortOrder = 0,
    bool IsActive = true);

public sealed record UpdateDictionaryItemRequest(
    [MaxLength(100)] string? Label,
    int? SortOrder,
    bool? IsActive);

[ApiController]
[Route("api/v1/dictionaries")]
[Authorize]
public sealed class DictionariesController : ControllerBase
{
    private readonly AppDbContext _dbContext;
    private readonly IAuthorizationScopeService _authScope;
    private readonly IAuditWriter _auditWriter;

    public DictionariesController(
        AppDbContext dbContext,
        IAuthorizationScopeService authScope,
        IAuditWriter auditWriter)
    {
        _dbContext = dbContext;
        _authScope = authScope;
        _auditWriter = auditWriter;
    }

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<DictionaryTypeDto>>> List(CancellationToken ct)
    {
        var types = await _dbContext.DictionaryTypes
            .AsNoTracking()
            .AsSplitQuery()
            .Include(t => t.Items)
            .OrderBy(t => t.Code)
            .ToListAsync(ct);

        return Ok(types.Select(MapType).ToList());
    }

    [HttpGet("{code}")]
    public async Task<ActionResult<DictionaryTypeDto>> GetByCode(string code, [FromQuery] bool includeInactive = false, CancellationToken ct = default)
    {
        var dto = await _dbContext.DictionaryTypes
            .AsNoTracking()
            .Where(t => t.Code == code && (includeInactive || t.IsActive))
            .Select(t => new DictionaryTypeDto(
                t.Id,
                t.Code,
                t.Name,
                t.Description,
                t.IsActive,
                t.Items
                    .Where(i => includeInactive || i.IsActive)
                    .OrderBy(i => i.SortOrder)
                    .ThenBy(i => i.Value)
                    .Select(i => new DictionaryItemDto(i.Id, i.Value, i.Label, i.SortOrder, i.IsActive))
                    .ToList()))
            .FirstOrDefaultAsync(ct)
            ?? throw ApiException.NotFound("DICTIONARY_NOT_FOUND", "字典不存在");

        return Ok(dto);
    }

    [HttpPost]
    public async Task<ActionResult<DictionaryTypeDto>> Create([FromBody] CreateDictionaryRequest request, CancellationToken ct)
    {
        var userId = User.GetRequiredUserId();
        var (actor, _) = await _authScope.RequirePermissionWithContextAsync(userId, PermissionCatalog.DictionariesManage, ct);

        var code = request.Code.Trim();
        if (await _dbContext.DictionaryTypes.AnyAsync(t => t.Code == code, ct))
        {
            throw ApiException.Conflict("DICTIONARY_CODE_EXISTS", "字典编码已存在");
        }

        var utcNow = DateTime.UtcNow;
        var entity = new DictionaryType
        {
            Id = Guid.NewGuid(),
            Code = code,
            Name = request.Name.Trim(),
            Description = request.Description?.Trim(),
            IsActive = true,
            CreatedAtUtc = utcNow,
            UpdatedAtUtc = utcNow
        };
        _dbContext.DictionaryTypes.Add(entity);
        _auditWriter.Stage(userId, actor.DisplayName, "dictionaries.create", "DictionaryType", entity.Code, "Success", HttpContext.TraceIdentifier);
        await _dbContext.SaveChangesAsync(ct);

        return Created($"/api/v1/dictionaries/{entity.Code}", MapType(entity));
    }

    [HttpPost("{code}/items")]
    public async Task<ActionResult<DictionaryItemDto>> AddItem(string code, [FromBody] CreateDictionaryItemRequest request, CancellationToken ct)
    {
        var userId = User.GetRequiredUserId();
        var (actor, _) = await _authScope.RequirePermissionWithContextAsync(userId, PermissionCatalog.DictionariesManage, ct);

        var type = await _dbContext.DictionaryTypes.FirstOrDefaultAsync(t => t.Code == code, ct)
            ?? throw ApiException.NotFound("DICTIONARY_NOT_FOUND", "字典不存在");

        var val = request.Value.Trim();
        if (await _dbContext.DictionaryItems.AnyAsync(i => i.DictionaryTypeId == type.Id && i.Value == val, ct))
        {
            throw ApiException.Conflict("DICTIONARY_ITEM_EXISTS", "字典项值已存在");
        }

        var utcNow = DateTime.UtcNow;
        var item = new DictionaryItem
        {
            Id = Guid.NewGuid(),
            DictionaryTypeId = type.Id,
            Value = val,
            Label = request.Label.Trim(),
            SortOrder = request.SortOrder,
            IsActive = request.IsActive,
            CreatedAtUtc = utcNow,
            UpdatedAtUtc = utcNow
        };
        _dbContext.DictionaryItems.Add(item);
        _auditWriter.Stage(userId, actor.DisplayName, "dictionaries.add_item", "DictionaryItem", $"{code}:{item.Value}", "Success", HttpContext.TraceIdentifier);
        await _dbContext.SaveChangesAsync(ct);

        return Created($"/api/v1/dictionaries/{code}/items/{item.Id}",
            new DictionaryItemDto(item.Id, item.Value, item.Label, item.SortOrder, item.IsActive));
    }

    [HttpPatch("{code}/items/{itemId:guid}")]
    public async Task<ActionResult<DictionaryItemDto>> UpdateItem(
        string code, Guid itemId, [FromBody] UpdateDictionaryItemRequest request, CancellationToken ct)
    {
        var userId = User.GetRequiredUserId();
        var (actor, _) = await _authScope.RequirePermissionWithContextAsync(userId, PermissionCatalog.DictionariesManage, ct);

        var item = await _dbContext.DictionaryItems
            .Include(i => i.DictionaryType)
            .FirstOrDefaultAsync(i => i.Id == itemId && i.DictionaryType.Code == code, ct)
            ?? throw ApiException.NotFound("DICTIONARY_ITEM_NOT_FOUND", "字典项不存在");

        if (!string.IsNullOrWhiteSpace(request.Label))
        {
            item.Label = request.Label.Trim();
        }
        if (request.SortOrder.HasValue)
        {
            item.SortOrder = request.SortOrder.Value;
        }
        if (request.IsActive.HasValue)
        {
            item.IsActive = request.IsActive.Value;
        }
        item.UpdatedAtUtc = DateTime.UtcNow;
        _auditWriter.Stage(userId, actor.DisplayName, "dictionaries.update_item", "DictionaryItem", $"{code}:{item.Value}", "Success", HttpContext.TraceIdentifier);
        await _dbContext.SaveChangesAsync(ct);

        return Ok(new DictionaryItemDto(item.Id, item.Value, item.Label, item.SortOrder, item.IsActive));
    }

    private static DictionaryTypeDto MapType(DictionaryType t) => new(
        t.Id, t.Code, t.Name, t.Description, t.IsActive,
        t.Items.OrderBy(i => i.SortOrder).ThenBy(i => i.Value)
            .Select(i => new DictionaryItemDto(i.Id, i.Value, i.Label, i.SortOrder, i.IsActive))
            .ToList());
}
