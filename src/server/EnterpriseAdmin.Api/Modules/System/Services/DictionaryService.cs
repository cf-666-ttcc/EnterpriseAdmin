using EnterpriseAdmin.Api.Common.Caching;
using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Common.Dictionaries;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Audit.Services;
using EnterpriseAdmin.Api.Modules.Permissions.Services;
using EnterpriseAdmin.Api.Modules.System.Entities;
using Microsoft.EntityFrameworkCore;

using EnterpriseAdmin.Api.Modules.System.Contracts;
using EnterpriseAdmin.Api.Modules.System.Dtos;
using Microsoft.Extensions.Caching.Hybrid;

namespace EnterpriseAdmin.Api.Modules.System.Services;

public sealed class DictionaryService
{
    public const string CacheRegionKey = "system.dictionaries";
    public const string CacheTag = "system:dictionaries";
    private const string AllCacheKey = "system:dictionaries:all";

    private readonly AppDbContext _dbContext;
    private readonly IAuthorizationScopeService _authScope;
    private readonly IAuditWriter _auditWriter;
    private readonly TimeProvider _timeProvider;
    private readonly IReadOnlyList<IDictionaryReferenceChecker> _referenceCheckers;
    private readonly HybridCache? _cache;
    private readonly IAppCache? _appCache;

    public DictionaryService(
        AppDbContext dbContext,
        IAuthorizationScopeService authScope,
        IAuditWriter auditWriter,
        TimeProvider? timeProvider = null,
        IEnumerable<IDictionaryReferenceChecker>? referenceCheckers = null,
        HybridCache? cache = null,
        IAppCache? appCache = null)
    {
        _dbContext = dbContext;
        _authScope = authScope;
        _auditWriter = auditWriter;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _referenceCheckers = (referenceCheckers ?? []).ToList();
        _cache = cache;
        _appCache = appCache;
    }

    public async Task<IReadOnlyList<DictionaryTypeDto>> ListAsync(CancellationToken ct)
    {
        if (_appCache is not null)
        {
            return await _appCache.GetOrCreateAsync(
                CacheRegionKey,
                AllCacheKey,
                async token => await LoadListAsync(token),
                [CacheTag],
                ct: ct);
        }

        if (_cache is null)
        {
            return await LoadListAsync(ct);
        }

        return await _cache.GetOrCreateAsync(
            AllCacheKey,
            async token => await LoadListAsync(token),
            new HybridCacheEntryOptions
            {
                LocalCacheExpiration = TimeSpan.FromMinutes(5),
                Flags = HybridCacheEntryFlags.DisableDistributedCache
            },
            [CacheTag],
            ct);
    }

    private async Task<List<DictionaryTypeDto>> LoadListAsync(CancellationToken ct)
    {
        var types = await _dbContext.DictionaryTypes
            .AsNoTracking()
            .AsSplitQuery()
            .Include(t => t.Items)
            .OrderBy(t => t.Code)
            .ToListAsync(ct);

        return types.Select(MapType).ToList();
    }

    public async Task<DictionaryTypeDto> GetByCodeAsync(DictionaryLookupQuery query, CancellationToken ct = default)
    {
        var code = query.Code;
        var includeInactive = query.IncludeInactive;
        var cacheKey = CodeCacheKey(code, includeInactive);
        if (_appCache is not null)
        {
            return await _appCache.GetOrCreateAsync(
                CacheRegionKey,
                cacheKey,
                async token => await LoadByCodeAsync(code, includeInactive, token),
                [CacheTag],
                ct: ct);
        }

        if (_cache is null)
        {
            return await LoadByCodeAsync(code, includeInactive, ct);
        }

        return await _cache.GetOrCreateAsync(
            cacheKey,
            async token => await LoadByCodeAsync(code, includeInactive, token),
            new HybridCacheEntryOptions
            {
                LocalCacheExpiration = TimeSpan.FromMinutes(5),
                Flags = HybridCacheEntryFlags.DisableDistributedCache
            },
            [CacheTag],
            ct);
    }

    internal static string CodeCacheKey(string code, bool includeInactive) =>
        $"system:dictionaries:code:{code}:{includeInactive}";

    private async Task<DictionaryTypeDto> LoadByCodeAsync(string code, bool includeInactive, CancellationToken ct) =>
        await _dbContext.DictionaryTypes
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
                    .Select(i => new DictionaryItemDto(i.Id, i.Value, i.Label, i.SortOrder, i.IsActive, i.RowVersion.ToString()))
                    .ToList()))
            .FirstOrDefaultAsync(ct)
            ?? throw ApiException.NotFound("DICTIONARY_NOT_FOUND", "字典不存在");

    private ValueTask InvalidateCacheAsync(CancellationToken ct) =>
        _appCache is not null
            ? _appCache.RemoveByTagAsync(CacheRegionKey, CacheTag, ct)
            : _cache?.RemoveByTagAsync(CacheTag, ct) ?? ValueTask.CompletedTask;

    internal async ValueTask EvictByCodeManuallyAsync(string code, CancellationToken ct)
    {
        if (_cache is null)
        {
            return;
        }

        await _cache.RemoveAsync(AllCacheKey, ct);
        await _cache.RemoveAsync(CodeCacheKey(code, false), ct);
        await _cache.RemoveAsync(CodeCacheKey(code, true), ct);
    }

    public async Task<DictionaryTypeDto> CreateAsync(CreateDictionaryCommand command, CancellationToken ct)
    {
        var userId = command.UserId;
        var traceId = command.TraceId;
        var request = command.Request;
        var (actor, _) = await _authScope.RequirePermissionWithContextAsync(new PermissionScopeQuery(userId, SystemModule.DictionariesManage), ct);

        var code = request.Code.Trim();
        if (await _dbContext.DictionaryTypes.AnyAsync(t => t.Code == code, ct))
        {
            throw ApiException.Conflict("DICTIONARY_CODE_EXISTS", "字典编码已存在");
        }

        var utcNow = _timeProvider.GetUtcNow().UtcDateTime;
        var entity = new DictionaryType
        {
            Id = Guid.CreateVersion7(),
            Code = code,
            Name = request.Name.Trim(),
            Description = request.Description?.Trim(),
            IsActive = true,
            CreatedAtUtc = utcNow,
            UpdatedAtUtc = utcNow
        };
        _dbContext.DictionaryTypes.Add(entity);
        _auditWriter.Stage(
            new global::EnterpriseAdmin.Api.Modules.Audit.Contracts.AuditEventCommand(
                userId,
                actor.DisplayName,
                "dictionaries.create",
                "DictionaryType",
                entity.Code,
                "Success",
                traceId,
                null
            )
        );
        await _dbContext.SaveChangesAsync(ct);
        await InvalidateCacheAsync(ct);

        return MapType(entity);
    }

    public async Task<DictionaryItemDto> AddItemAsync(AddDictionaryItemCommand command, CancellationToken ct)
    {
        var userId = command.UserId;
        var traceId = command.TraceId;
        var code = command.Code;
        var request = command.Request;
        var (actor, _) = await _authScope.RequirePermissionWithContextAsync(new PermissionScopeQuery(userId, SystemModule.DictionariesManage), ct);

        var type = await _dbContext.DictionaryTypes.FirstOrDefaultAsync(t => t.Code == code, ct)
            ?? throw ApiException.NotFound("DICTIONARY_NOT_FOUND", "字典不存在");

        var val = request.Value.Trim();
        if (await _dbContext.DictionaryItems.AnyAsync(i => i.DictionaryTypeId == type.Id && i.Value == val, ct))
        {
            throw ApiException.Conflict("DICTIONARY_ITEM_EXISTS", "字典项值已存在");
        }

        var utcNow = _timeProvider.GetUtcNow().UtcDateTime;
        var item = new DictionaryItem
        {
            Id = Guid.CreateVersion7(),
            DictionaryTypeId = type.Id,
            Value = val,
            Label = request.Label.Trim(),
            SortOrder = request.SortOrder,
            IsActive = request.IsActive,
            CreatedAtUtc = utcNow,
            UpdatedAtUtc = utcNow
        };
        _dbContext.DictionaryItems.Add(item);
        _auditWriter.Stage(
            new global::EnterpriseAdmin.Api.Modules.Audit.Contracts.AuditEventCommand(
                userId,
                actor.DisplayName,
                "dictionaries.add_item",
                "DictionaryItem",
                $"{code}:{item.Value}",
                "Success",
                traceId,
                null
            )
        );
        await _dbContext.SaveChangesAsync(ct);
        await InvalidateCacheAsync(ct);

        return new DictionaryItemDto(item.Id, item.Value, item.Label, item.SortOrder, item.IsActive, item.RowVersion.ToString());
    }

    public async Task<DictionaryItemDto> UpdateItemAsync(UpdateDictionaryItemCommand command, CancellationToken ct)
    {
        var userId = command.UserId;
        var traceId = command.TraceId;
        var code = command.Code;
        var itemId = command.ItemId;
        var request = command.Request;
        var (actor, _) = await _authScope.RequirePermissionWithContextAsync(new PermissionScopeQuery(userId, SystemModule.DictionariesManage), ct);

        var item = await _dbContext.DictionaryItems
            .Include(i => i.DictionaryType)
            .FirstOrDefaultAsync(i => i.Id == itemId && i.DictionaryType.Code == code, ct)
            ?? throw ApiException.NotFound("DICTIONARY_ITEM_NOT_FOUND", "字典项不存在");

        item.CheckVersion(request.RowVersion);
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
        item.UpdatedAtUtc = _timeProvider.GetUtcNow().UtcDateTime;
        _auditWriter.Stage(
            new global::EnterpriseAdmin.Api.Modules.Audit.Contracts.AuditEventCommand(
                userId,
                actor.DisplayName,
                "dictionaries.update_item",
                "DictionaryItem",
                $"{code}:{item.Value}",
                "Success",
                traceId,
                null
            )
        );
        await _dbContext.SaveChangesAsync(ct);
        await InvalidateCacheAsync(ct);

        return new DictionaryItemDto(item.Id, item.Value, item.Label, item.SortOrder, item.IsActive, item.RowVersion.ToString());
    }

    public async Task<DictionaryItemReferencesDto> GetItemReferencesAsync(DictionaryItemReferencesQuery query, CancellationToken ct)
    {
        var userId = query.UserId;
        var code = query.Code;
        var itemId = query.ItemId;
        await _authScope.RequirePermissionWithContextAsync(new PermissionScopeQuery(userId, SystemModule.DictionariesManage), ct);

        var item = await _dbContext.DictionaryItems
            .AsNoTracking()
            .Where(i => i.Id == itemId && i.DictionaryType.Code == code)
            .Select(i => new { i.Value, TypeCode = i.DictionaryType.Code })
            .FirstOrDefaultAsync(ct)
            ?? throw ApiException.NotFound("DICTIONARY_ITEM_NOT_FOUND", "字典项不存在");

        var matchingCheckers = _referenceCheckers
            .Where(c => string.Equals(c.DictionaryCode, item.TypeCode, StringComparison.Ordinal))
            .ToList();

        var details = new List<DictionaryReferenceSummary>(matchingCheckers.Count);
        foreach (var checker in matchingCheckers)
        {
            details.Add(await checker.CountReferencesAsync(item.Value, ct));
        }

        var totalCount = details.Sum(d => d.Count);
        var activeDetails = details.Where(d => d.Count > 0).ToList();
        var summary = activeDetails.Count > 0
            ? string.Join("、", activeDetails.Select(d => $"{d.DisplayName}（{d.Count} 条）"))
            : null;

        return new DictionaryItemReferencesDto(
            item.TypeCode,
            item.Value,
            totalCount,
            summary,
            details);
    }

    private static DictionaryTypeDto MapType(DictionaryType t) => new(
        t.Id, t.Code, t.Name, t.Description, t.IsActive,
        t.Items.OrderBy(i => i.SortOrder).ThenBy(i => i.Value)
            .Select(i => new DictionaryItemDto(i.Id, i.Value, i.Label, i.SortOrder, i.IsActive, i.RowVersion.ToString()))
            .ToList());
}
