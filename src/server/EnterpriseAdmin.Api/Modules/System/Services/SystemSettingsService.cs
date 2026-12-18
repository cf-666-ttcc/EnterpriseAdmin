using System.Globalization;
using System.Text.Json;
using EnterpriseAdmin.Api.Common.Caching;
using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Common.Models;
using EnterpriseAdmin.Api.Common.Persistence;
using EnterpriseAdmin.Api.Common.Security;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Audit.Services;
using EnterpriseAdmin.Api.Modules.Jobs.Contracts;
using EnterpriseAdmin.Api.Modules.Jobs.Services;
using EnterpriseAdmin.Api.Modules.Permissions.Services;
using EnterpriseAdmin.Api.Modules.System.Domain;
using EnterpriseAdmin.Api.Modules.System.Dtos;
using EnterpriseAdmin.Api.Modules.System.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Hybrid;
using Npgsql;

namespace EnterpriseAdmin.Api.Modules.System.Services;

public sealed class SystemSettingsService
{
    public const string PublicBrandRegionKey = "system.public-brand";
    public const string PublicBrandCacheTag = "system:public-brand";

    private static readonly HashSet<string> ValidBrandLogoContentTypes = new(
        ["image/png", "image/jpeg"],
        StringComparer.OrdinalIgnoreCase);

    private static readonly FileResource BrandLogoResource = new(
        SystemSettingValidator.BrandLogoPurpose,
        SystemSettingValidator.BrandLogoResourceType,
        SystemSettingValidator.BrandLogoResourceId);

    private readonly AppDbContext _dbContext;
    private readonly IAuthorizationScopeService _authScope;
    private readonly IAuditWriter _auditWriter;
    private readonly SystemSettingValidator _settings;
    private readonly IFileReferences? _fileReferences;
    private readonly IFileStorage? _fileStorage;
    private readonly TimeProvider _timeProvider;
    private readonly HybridCache? _cache;
    private readonly IAppCache? _appCache;
    private readonly ISecurityPolicyProvider? _securityPolicy;
    private readonly IHttpContextAccessor? _httpContextAccessor;

    public SystemSettingsService(
        AppDbContext dbContext,
        IAuthorizationScopeService authScope,
        IAuditWriter auditWriter,
        SystemSettingValidator settings,
        IFileReferences? fileReferences = null,
        IFileStorage? fileStorage = null,
        TimeProvider? timeProvider = null,
        HybridCache? cache = null,
        IAppCache? appCache = null,
        ISecurityPolicyProvider? securityPolicy = null,
        IHttpContextAccessor? httpContextAccessor = null)
    {
        _dbContext = dbContext;
        _authScope = authScope;
        _auditWriter = auditWriter;
        _settings = settings;
        _fileReferences = fileReferences;
        _fileStorage = fileStorage;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _cache = cache;
        _appCache = appCache;
        _securityPolicy = securityPolicy;
        _httpContextAccessor = httpContextAccessor;
    }

    public async Task<PublicBrandDto> GetPublicBrandAsync(CancellationToken ct)
    {
        var cacheKey = $"system:public-brand:{_fileStorage is not null}";
        if (_appCache is not null)
        {
            return await _appCache.GetOrCreateAsync(
                PublicBrandRegionKey,
                cacheKey,
                async token => await LoadPublicBrandAsync(token),
                [PublicBrandCacheTag],
                ct: ct);
        }

        if (_cache is null)
        {
            return await LoadPublicBrandAsync(ct);
        }

        return await _cache.GetOrCreateAsync(
            cacheKey,
            async token => await LoadPublicBrandAsync(token),
            new HybridCacheEntryOptions
            {
                LocalCacheExpiration = TimeSpan.FromMinutes(5),
                Flags = HybridCacheEntryFlags.DisableDistributedCache
            },
            [PublicBrandCacheTag],
            ct);
    }

    public async ValueTask InvalidatePublicBrandCacheAsync(CancellationToken ct = default)
    {
        if (_appCache is not null)
        {
            await _appCache.RemoveByTagAsync(PublicBrandRegionKey, PublicBrandCacheTag, ct);
        }
        else if (_cache is not null)
        {
            await _cache.RemoveByTagAsync(PublicBrandCacheTag, ct);
        }

        if (_securityPolicy is not null)
        {
            await _securityPolicy.InvalidateAsync(ct);
        }
    }

    private async Task<PublicBrandDto> LoadPublicBrandAsync(CancellationToken ct)
    {
        string[] keys =
        [
            SystemSettingValidator.SiteName,
            SystemSettingValidator.BrandPrimaryColor,
            SystemSettingValidator.SiteLogoFileId,
            SystemSettingValidator.DefaultLocale,
            SystemSettingValidator.DefaultTimezone,
            SystemSettingValidator.DefaultDateFormat,
            SystemSettingValidator.MaintenanceModeEnabled,
            SystemSettingValidator.MaintenanceMessage,
            SystemSettingValidator.SiteBannerEnabled,
            SystemSettingValidator.SiteBannerMessage,
            SystemSettingValidator.SiteBannerLevel
        ];

        var saved = await _dbContext.SystemSettings
            .AsNoTracking()
            .Where(s => keys.Contains(s.Key))
            .ToDictionaryAsync(s => s.Key, StringComparer.Ordinal, ct);

        string Resolve(string key, string fallback) =>
            _settings.Definitions.TryGetValue(key, out var def)
                ? def.Resolve(saved.TryGetValue(key, out var entity) ? entity.Value : null)
                : fallback;

        var siteName = Resolve(SystemSettingValidator.SiteName, "企业后台管理框架");
        var primaryColor = Resolve(SystemSettingValidator.BrandPrimaryColor, SystemSettingValidator.DefaultBrandPrimaryColor);
        var defaultLocale = Resolve(SystemSettingValidator.DefaultLocale, "zh-CN");
        var defaultTimezone = Resolve(SystemSettingValidator.DefaultTimezone, "Asia/Shanghai");
        var defaultDateFormat = Resolve(SystemSettingValidator.DefaultDateFormat, "YYYY-MM-DD");
        var maintenanceModeEnabled = string.Equals(Resolve(SystemSettingValidator.MaintenanceModeEnabled, "false"), "true", StringComparison.OrdinalIgnoreCase);
        var maintenanceMessage = Resolve(SystemSettingValidator.MaintenanceMessage, SystemSettingValidator.DefaultMaintenanceMessage);
        var siteBannerEnabled = string.Equals(Resolve(SystemSettingValidator.SiteBannerEnabled, "false"), "true", StringComparison.OrdinalIgnoreCase);
        var siteBannerMessage = Resolve(SystemSettingValidator.SiteBannerMessage, string.Empty);
        var siteBannerLevel = Resolve(SystemSettingValidator.SiteBannerLevel, SystemSettingValidator.DefaultSiteBannerLevel);

        string? logoUrl = null;
        var hasCustomLogo = false;
        if (saved.TryGetValue(SystemSettingValidator.SiteLogoFileId, out var logoSetting)
            && Guid.TryParse(logoSetting.Value, out var logoFileId)
            && logoFileId != Guid.Empty
            && _fileStorage is not null)
        {
            var resourceId = SystemSettingValidator.BrandLogoResourceId.ToString();
            var hasActiveLogo = await _dbContext.FileLinks
                .AsNoTracking()
                .AnyAsync(l =>
                    l.FileId == logoFileId
                    && l.ResourceType == SystemSettingValidator.BrandLogoResourceType
                    && l.ResourceId == resourceId
                    && l.Purpose == SystemSettingValidator.BrandLogoPurpose
                    && l.File != null
                    && l.File.Status == "Active"
                    && l.File.Purpose == SystemSettingValidator.BrandLogoPurpose, ct);

            if (hasActiveLogo)
            {
                hasCustomLogo = true;
                logoUrl = $"/api/v1/settings/brand-logo?v={logoSetting.RowVersion:N}";
            }
        }

        return new PublicBrandDto(
            siteName,
            primaryColor,
            logoUrl,
            hasCustomLogo,
            defaultLocale,
            defaultTimezone,
            defaultDateFormat,
            maintenanceModeEnabled,
            maintenanceMessage,
            siteBannerEnabled,
            siteBannerMessage,
            siteBannerLevel);
    }

    public async Task<(Stream Stream, string ContentType)> OpenPublishedBrandLogoAsync(CancellationToken ct)
    {
        if (_fileStorage is null)
        {
            throw ApiException.NotFound("BRAND_LOGO_NOT_FOUND", "当前未配置自定义品牌 Logo");
        }

        var savedLogoValue = await _dbContext.SystemSettings
            .AsNoTracking()
            .Where(s => s.Key == SystemSettingValidator.SiteLogoFileId)
            .Select(s => s.Value)
            .SingleOrDefaultAsync(ct);

        if (!Guid.TryParse(savedLogoValue, out var logoFileId) || logoFileId == Guid.Empty)
        {
            throw ApiException.NotFound("BRAND_LOGO_NOT_FOUND", "当前未配置自定义品牌 Logo");
        }

        var resourceId = SystemSettingValidator.BrandLogoResourceId.ToString();
        var file = await _dbContext.FileLinks
            .AsNoTracking()
            .Where(l =>
                l.FileId == logoFileId
                && l.ResourceType == SystemSettingValidator.BrandLogoResourceType
                && l.ResourceId == resourceId
                && l.Purpose == SystemSettingValidator.BrandLogoPurpose
                && l.File != null
                && l.File.Status == "Active"
                && l.File.Purpose == SystemSettingValidator.BrandLogoPurpose)
            .Select(l => new { l.File!.StorageKey, l.File.ContentType })
            .FirstOrDefaultAsync(ct)
            ?? throw ApiException.NotFound("BRAND_LOGO_NOT_FOUND", "品牌 Logo 文件不存在或已失效");

        var stream = await _fileStorage.OpenReadAsync(file.StorageKey, ct)
            ?? throw ApiException.NotFound("BRAND_LOGO_NOT_FOUND", "品牌 Logo 文件内容已清理");

        return (stream, file.ContentType);
    }

    public async Task<IReadOnlyList<SettingGroupDto>> GetGroupsAsync(Guid userId, CancellationToken ct)
    {
        await _authScope.RequirePermissionWithContextAsync(userId, SystemModule.SettingsManage, ct);

        var saved = await _dbContext.SystemSettings
            .AsNoTracking()
            .ToDictionaryAsync(s => s.Key, StringComparer.Ordinal, ct);

        var latestVersions = await _dbContext.Set<SettingRevision>()
            .AsNoTracking()
            .GroupBy(r => r.Group)
            .Select(g => new { Group = g.Key, VersionNumber = g.Max(r => r.VersionNumber) })
            .ToDictionaryAsync(x => x.Group, x => x.VersionNumber, StringComparer.Ordinal, ct);

        var result = new List<SettingGroupDto>();
        foreach (var groupKey in _settings.GetOrderedGroupKeys())
        {
            var version = latestVersions.GetValueOrDefault(groupKey, 0);
            result.Add(BuildGroupDto(groupKey, version, saved));
        }

        return result;
    }

    public async Task<SettingGroupDto> PatchGroupAsync(
        Guid userId,
        string group,
        PatchSettingGroupRequest? request,
        string traceId,
        CancellationToken ct)
    {
        var (actor, _) = await _authScope.RequirePermissionWithContextAsync(userId, SystemModule.SettingsManage, ct);

        var normalizedGroup = group?.Trim().ToLowerInvariant() ?? string.Empty;
        if (!_settings.Groups.TryGetValue(normalizedGroup, out var groupDefinitions))
        {
            throw ApiException.BadRequest("SETTING_GROUP_NOT_FOUND", $"不存在的系统参数分组：{group}");
        }

        if (request is null)
        {
            throw ApiException.BadRequest("VALIDATION_ERROR", "请求体不能为空");
        }

        var reason = request.Reason?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(reason))
        {
            throw ApiException.BadRequest("VALIDATION_ERROR", "请填写系统参数变更原因",
                new Dictionary<string, string[]> { ["reason"] = ["请填写变更原因"] });
        }
        if (reason.Length > 500)
        {
            throw ApiException.BadRequest("VALIDATION_ERROR", "变更原因不能超过 500 个字符",
                new Dictionary<string, string[]> { ["reason"] = ["变更原因不能超过 500 个字符"] });
        }

        if (request.Values is null || request.Values.Count == 0)
        {
            throw ApiException.BadRequest("VALIDATION_ERROR", "至少需要提供一个要更新的系统参数");
        }

        var groupDefByKey = groupDefinitions.ToDictionary(d => d.Key, StringComparer.Ordinal);
        foreach (var key in request.Values.Keys)
        {
            if (!_settings.Definitions.ContainsKey(key) || !groupDefByKey.ContainsKey(key))
            {
                throw ApiException.BadRequest("SETTING_KEY_NOT_ALLOWED", $"不允许修改或不属于当前分组的系统参数：{key}",
                    new Dictionary<string, string[]> { [key] = [$"参数 {key} 未注册或不属于分组 {normalizedGroup}"] });
            }
        }

        var result = await ExecuteSettingRevisionTransactionAsync(async token =>
        {
            var utcNow = _timeProvider.GetUtcNow().UtcDateTime;
            var currentVersion = await GetCurrentGroupVersionAsync(normalizedGroup, token);
            if (request.ExpectedVersion != currentVersion)
            {
                throw ApiException.Conflict("SETTING_VERSION_CONFLICT", "该分组系统参数已被其他人修改，请刷新后重试");
            }

            var groupKeys = groupDefByKey.Keys.ToArray();
            var existingRows = await _dbContext.SystemSettings
                .Where(s => groupKeys.Contains(s.Key))
                .ToDictionaryAsync(s => s.Key, StringComparer.Ordinal, token);

            // Atomic all-or-nothing validation BEFORE mutating any DB entity or file link.
            var normalizedValues = new Dictionary<string, string>(StringComparer.Ordinal);
            var validationErrors = new Dictionary<string, string[]>(StringComparer.Ordinal);
            Guid? validatedLogoFileId = null;
            Guid? logoLinkOwnerId = null;
            var logoChanged = false;

            foreach (var (key, rawValue) in request.Values)
            {
                var def = groupDefByKey[key];
                var trimmed = rawValue?.Trim() ?? string.Empty;
                var normalized = def.Normalize(trimmed);
                if (normalized is null)
                {
                    validationErrors[key] = [def.ValidationMessage];
                    continue;
                }

                if (string.Equals(key, SystemSettingValidator.SiteLogoFileId, StringComparison.Ordinal))
                {
                    var currentLogo = existingRows.TryGetValue(key, out var existingLogo)
                        ? def.Resolve(existingLogo.Value)
                        : def.DefaultValue;
                    logoChanged = !string.Equals(currentLogo, normalized, StringComparison.Ordinal);

                    if (logoChanged && !string.IsNullOrEmpty(normalized))
                    {
                        var parsedLogoId = Guid.Parse(normalized);
                        var logoCheck = await ValidateBrandLogoFileAsync(userId, parsedLogoId, allowAnyOwner: false, utcNow, token);
                        if (!logoCheck.IsValid)
                        {
                            if (logoCheck.IsStorageDisabled)
                            {
                                throw ApiException.Conflict("FILE_STORAGE_DISABLED", "当前环境未启用文件服务，无法绑定品牌 Logo");
                            }
                            validationErrors[key] = [logoCheck.ErrorMessage!];
                            continue;
                        }
                        validatedLogoFileId = parsedLogoId;
                        logoLinkOwnerId = logoCheck.OwnerId;
                    }
                }

                normalizedValues[key] = normalized;
            }

            if (validationErrors.Count > 0)
            {
                throw ApiException.BadRequest("VALIDATION_ERROR", "系统参数校验失败，整组未写入", validationErrors);
            }

            // Compute before/after snapshot and diff
            var beforeSnapshot = new Dictionary<string, string?>(StringComparer.Ordinal);
            var afterSnapshot = new Dictionary<string, string?>(StringComparer.Ordinal);
            var diff = new List<SettingDiffEntry>();

            foreach (var def in groupDefinitions)
            {
                var beforeVal = existingRows.TryGetValue(def.Key, out var row) ? def.Resolve(row.Value) : def.DefaultValue;
                beforeSnapshot[def.Key] = beforeVal;
                var afterVal = normalizedValues.TryGetValue(def.Key, out var nextVal) ? nextVal : beforeVal;
                afterSnapshot[def.Key] = afterVal;

                if (!string.Equals(beforeVal, afterVal, StringComparison.Ordinal))
                {
                    diff.Add(new SettingDiffEntry(def.Key, beforeVal, afterVal));
                }
            }

            ValidateCrossFieldAndSelfLockout(normalizedGroup, afterSnapshot);

            if (logoChanged)
            {
                await UpdateBrandLogoLinkAsync(logoLinkOwnerId ?? userId, validatedLogoFileId, token);
            }

            foreach (var (key, value) in normalizedValues)
            {
                UpsertSettingRow(existingRows, groupDefByKey[key], value, userId, utcNow);
            }

            var nextVersion = currentVersion + 1;
            var revision = new SettingRevision
            {
                Id = Guid.CreateVersion7(),
                Group = normalizedGroup,
                VersionNumber = nextVersion,
                ValuesJson = JsonSerializer.Serialize(afterSnapshot),
                DiffJson = JsonSerializer.Serialize(diff),
                Reason = reason,
                RestoredFromRevisionId = null,
                ActorId = userId,
                ActorName = actor.DisplayName,
                TraceId = traceId,
                CreatedAtUtc = utcNow
            };
            _dbContext.Set<SettingRevision>().Add(revision);

            var changedKeys = diff.Count > 0
                ? string.Join(",", diff.Select(d => d.Key).OrderBy(k => k, StringComparer.Ordinal))
                : string.Join(",", normalizedValues.Keys.OrderBy(k => k, StringComparer.Ordinal));

            _auditWriter.Stage(
                userId,
                actor.DisplayName,
                "settings.update_group",
                "SettingGroup",
                normalizedGroup,
                "Success",
                traceId,
                new Dictionary<string, object?>
                {
                    ["settingGroup"] = normalizedGroup,
                    ["settingVersion"] = nextVersion,
                    ["settingKey"] = changedKeys,
                    ["reason"] = reason
                });

            await _dbContext.SaveChangesAsync(token);
            return BuildGroupDto(normalizedGroup, nextVersion, existingRows);
        }, ct);

        await InvalidatePublicBrandCacheAsync(ct);
        return result;
    }

    public async Task<PagedResult<SettingRevisionDto>> GetHistoryAsync(
        Guid userId,
        string? group,
        int? page,
        int? pageSize,
        CancellationToken ct)
    {
        await _authScope.RequirePermissionWithContextAsync(userId, SystemModule.SettingsManage, ct);
        var (p, ps) = PaginationHelper.Normalize(page, pageSize);

        var query = _dbContext.Set<SettingRevision>().AsNoTracking();
        if (!string.IsNullOrWhiteSpace(group))
        {
            var normalizedGroup = group.Trim().ToLowerInvariant();
            query = query.Where(r => r.Group == normalizedGroup);
        }

        var total = await query.CountAsync(ct);
        var rows = await query
            .OrderByDescending(r => r.CreatedAtUtc)
            .ThenByDescending(r => r.VersionNumber)
            .ThenByDescending(r => r.Id)
            .Skip((p - 1) * ps)
            .Take(ps)
            .ToListAsync(ct);

        var items = rows.Select(MapRevisionDto).ToList();
        return new PagedResult<SettingRevisionDto>(items, p, ps, total);
    }

    public async Task<SettingGroupDto> RestoreRevisionAsync(
        Guid userId,
        Guid revisionId,
        RestoreSettingRevisionRequest? request,
        string traceId,
        CancellationToken ct)
    {
        var (actor, _) = await _authScope.RequirePermissionWithContextAsync(userId, SystemModule.SettingsManage, ct);

        if (request is null)
        {
            throw ApiException.BadRequest("VALIDATION_ERROR", "请求体不能为空");
        }

        var reason = request.Reason?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(reason))
        {
            throw ApiException.BadRequest("VALIDATION_ERROR", "请填写回滚原因",
                new Dictionary<string, string[]> { ["reason"] = ["请填写回滚原因"] });
        }
        if (reason.Length > 500)
        {
            throw ApiException.BadRequest("VALIDATION_ERROR", "回滚原因不能超过 500 个字符",
                new Dictionary<string, string[]> { ["reason"] = ["回滚原因不能超过 500 个字符"] });
        }

        var result = await ExecuteSettingRevisionTransactionAsync(async token =>
        {
            var utcNow = _timeProvider.GetUtcNow().UtcDateTime;
            var targetRevision = await _dbContext.Set<SettingRevision>()
                .AsNoTracking()
                .FirstOrDefaultAsync(r => r.Id == revisionId, token)
                ?? throw ApiException.NotFound("SETTING_REVISION_NOT_FOUND", "历史参数版本不存在");

            var targetGroup = targetRevision.Group;
            if (!_settings.Groups.TryGetValue(targetGroup, out var groupDefinitions))
            {
                throw ApiException.BadRequest("SETTING_GROUP_NOT_FOUND", $"目标版本的参数分组不再受支持：{targetGroup}");
            }

            var currentVersion = await GetCurrentGroupVersionAsync(targetGroup, token);
            if (request.ExpectedVersion != currentVersion)
            {
                throw ApiException.Conflict("SETTING_VERSION_CONFLICT", "该分组系统参数已被其他人修改，请刷新后重试");
            }

            var revisionValues = JsonSerializer.Deserialize<Dictionary<string, string?>>(targetRevision.ValuesJson)
                ?? new Dictionary<string, string?>(StringComparer.Ordinal);

            var groupDefByKey = groupDefinitions.ToDictionary(d => d.Key, StringComparer.Ordinal);
            var groupKeys = groupDefByKey.Keys.ToArray();
            var existingRows = await _dbContext.SystemSettings
                .Where(s => groupKeys.Contains(s.Key))
                .ToDictionaryAsync(s => s.Key, StringComparer.Ordinal, token);

            var normalizedValues = new Dictionary<string, string>(StringComparer.Ordinal);
            var validationErrors = new Dictionary<string, string[]>(StringComparer.Ordinal);
            Guid? restoredLogoFileId = null;
            Guid? logoLinkOwnerId = null;
            var logoChanged = false;

            foreach (var def in groupDefinitions)
            {
                var raw = revisionValues.TryGetValue(def.Key, out var storedVal)
                    ? storedVal?.Trim() ?? string.Empty
                    : def.DefaultValue;
                var normalized = def.Normalize(raw);
                if (normalized is null)
                {
                    validationErrors[def.Key] = [def.ValidationMessage];
                    continue;
                }

                if (string.Equals(def.Key, SystemSettingValidator.SiteLogoFileId, StringComparison.Ordinal))
                {
                    var currentLogo = existingRows.TryGetValue(def.Key, out var existingLogo)
                        ? def.Resolve(existingLogo.Value)
                        : def.DefaultValue;
                    logoChanged = !string.Equals(currentLogo, normalized, StringComparison.Ordinal);

                    if (logoChanged && !string.IsNullOrEmpty(normalized))
                    {
                        var parsedLogoId = Guid.Parse(normalized);
                        var logoCheck = await ValidateBrandLogoFileAsync(userId, parsedLogoId, allowAnyOwner: true, utcNow, token);
                        if (!logoCheck.IsValid)
                        {
                            if (logoCheck.IsStorageDisabled)
                            {
                                throw ApiException.Conflict("FILE_STORAGE_DISABLED", "当前环境未启用文件服务，无法恢复包含品牌 Logo 的历史版本");
                            }
                            throw ApiException.Conflict("BRAND_LOGO_FILE_UNAVAILABLE", "历史版本引用的品牌 Logo 文件已过期或不可用，无法恢复");
                        }
                        restoredLogoFileId = parsedLogoId;
                        logoLinkOwnerId = logoCheck.OwnerId;
                    }
                }

                normalizedValues[def.Key] = normalized;
            }

            if (validationErrors.Count > 0)
            {
                throw ApiException.BadRequest("VALIDATION_ERROR", "历史版本参数不再满足当前校验规则，无法回滚", validationErrors);
            }

            var afterSnapshot = new Dictionary<string, string?>(StringComparer.Ordinal);
            var diff = new List<SettingDiffEntry>();

            foreach (var def in groupDefinitions)
            {
                var beforeVal = existingRows.TryGetValue(def.Key, out var row) ? def.Resolve(row.Value) : def.DefaultValue;
                var afterVal = normalizedValues[def.Key];
                afterSnapshot[def.Key] = afterVal;
                if (!string.Equals(beforeVal, afterVal, StringComparison.Ordinal))
                {
                    diff.Add(new SettingDiffEntry(def.Key, beforeVal, afterVal));
                }
            }

            ValidateCrossFieldAndSelfLockout(targetGroup, afterSnapshot);

            if (logoChanged)
            {
                await UpdateBrandLogoLinkAsync(logoLinkOwnerId ?? userId, restoredLogoFileId, token);
            }

            foreach (var (key, value) in normalizedValues)
            {
                UpsertSettingRow(existingRows, groupDefByKey[key], value, userId, utcNow);
            }

            var nextVersion = currentVersion + 1;
            var newRevision = new SettingRevision
            {
                Id = Guid.CreateVersion7(),
                Group = targetGroup,
                VersionNumber = nextVersion,
                ValuesJson = JsonSerializer.Serialize(afterSnapshot),
                DiffJson = JsonSerializer.Serialize(diff),
                Reason = reason,
                RestoredFromRevisionId = targetRevision.Id,
                ActorId = userId,
                ActorName = actor.DisplayName,
                TraceId = traceId,
                CreatedAtUtc = utcNow
            };
            _dbContext.Set<SettingRevision>().Add(newRevision);

            _auditWriter.Stage(
                userId,
                actor.DisplayName,
                "settings.restore_revision",
                "SettingGroup",
                targetGroup,
                "Success",
                traceId,
                new Dictionary<string, object?>
                {
                    ["settingGroup"] = targetGroup,
                    ["settingVersion"] = nextVersion,
                    ["restoredFromRevisionId"] = targetRevision.Id,
                    ["settingKey"] = string.Join(",", diff.Select(d => d.Key).OrderBy(k => k, StringComparer.Ordinal)),
                    ["reason"] = reason
                });

            await _dbContext.SaveChangesAsync(token);
            return BuildGroupDto(targetGroup, nextVersion, existingRows);
        }, ct);

        await InvalidatePublicBrandCacheAsync(ct);
        return result;
    }

    public void EnsureClientNotLockedOutByAllowlist(string? allowlistCsv)
    {
        if (string.IsNullOrWhiteSpace(allowlistCsv))
        {
            return;
        }

        var clientIp = ClientNetworkHelper.GetClientIp(_httpContextAccessor?.HttpContext);
        if (!string.IsNullOrWhiteSpace(clientIp) && !ClientNetworkHelper.IsIpAllowed(clientIp, allowlistCsv))
        {
            throw ApiException.BadRequest(
                "SECURITY_POLICY_SELF_LOCKOUT",
                $"当前客户端 IP（{clientIp}）不在新的白名单范围内，为防止误锁已拒绝保存",
                new Dictionary<string, string[]>
                {
                    [SystemSettingValidator.AdminIpAllowlist] = [$"当前客户端 IP（{clientIp}）未命中新白名单"]
                });
        }
    }

    private void ValidateCrossFieldAndSelfLockout(string group, Dictionary<string, string?> afterSnapshot)
    {
        if (string.Equals(group, SystemSettingValidator.GroupMaintenance, StringComparison.Ordinal))
        {
            var bannerEnabled = string.Equals(
                afterSnapshot.GetValueOrDefault(SystemSettingValidator.SiteBannerEnabled),
                "true",
                StringComparison.OrdinalIgnoreCase);
            var bannerMessage = afterSnapshot.GetValueOrDefault(SystemSettingValidator.SiteBannerMessage);
            if (bannerEnabled && string.IsNullOrWhiteSpace(bannerMessage))
            {
                throw ApiException.BadRequest(
                    "VALIDATION_ERROR",
                    "启用全站公告横幅时，横幅内容不能为空",
                    new Dictionary<string, string[]>
                    {
                        [SystemSettingValidator.SiteBannerMessage] = ["启用全站公告横幅时，横幅内容不能为空"]
                    });
            }
        }

        if (string.Equals(group, SystemSettingValidator.GroupSecurity, StringComparison.Ordinal)
            && afterSnapshot.TryGetValue(SystemSettingValidator.AdminIpAllowlist, out var allowlist))
        {
            EnsureClientNotLockedOutByAllowlist(allowlist);
        }
    }

    private async Task<SettingGroupDto> ExecuteSettingRevisionTransactionAsync(
        Func<CancellationToken, Task<SettingGroupDto>> action,
        CancellationToken ct)
    {
        try
        {
            return await PostgresRetry.ExecuteSerializableAsync(_dbContext, action, ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            throw ApiException.Conflict("SETTING_VERSION_CONFLICT", "该分组系统参数存在并发写入冲突，请刷新后重试");
        }
    }

    private async Task<int> GetCurrentGroupVersionAsync(string group, CancellationToken ct) =>
        await _dbContext.Set<SettingRevision>()
            .AsNoTracking()
            .Where(r => r.Group == group)
            .MaxAsync(r => (int?)r.VersionNumber, ct) ?? 0;

    private sealed record LogoValidationResult(bool IsValid, Guid? OwnerId = null, string? ErrorMessage = null, bool IsStorageDisabled = false);

    private async Task<LogoValidationResult> ValidateBrandLogoFileAsync(
        Guid actorUserId,
        Guid fileId,
        bool allowAnyOwner,
        DateTime utcNow,
        CancellationToken ct)
    {
        if (_fileReferences is null || !_fileReferences.Enabled)
        {
            return new LogoValidationResult(false, IsStorageDisabled: true);
        }

        var file = await _dbContext.Files
            .AsNoTracking()
            .FirstOrDefaultAsync(f => f.Id == fileId, ct);

        if (file is null
            || !string.Equals(file.Status, "Active", StringComparison.OrdinalIgnoreCase)
            || (file.ExpiresAtUtc.HasValue && file.ExpiresAtUtc.Value <= utcNow))
        {
            return new LogoValidationResult(false, ErrorMessage: "品牌 Logo 文件不存在或已过期，请重新上传");
        }

        if (!allowAnyOwner && file.OwnerId != actorUserId)
        {
            var resourceId = SystemSettingValidator.BrandLogoResourceId.ToString();
            var alreadySiteBrand = await _dbContext.FileLinks
                .AsNoTracking()
                .AnyAsync(l => l.FileId == fileId
                    && l.ResourceType == SystemSettingValidator.BrandLogoResourceType
                    && l.ResourceId == resourceId
                    && l.Purpose == SystemSettingValidator.BrandLogoPurpose, ct);
            if (!alreadySiteBrand)
            {
                return new LogoValidationResult(false, ErrorMessage: "品牌 Logo 文件不属于当前操作人，请重新上传");
            }
        }

        if (!string.Equals(file.Purpose, SystemSettingValidator.BrandLogoPurpose, StringComparison.OrdinalIgnoreCase)
            || !ValidBrandLogoContentTypes.Contains(file.ContentType))
        {
            return new LogoValidationResult(false, ErrorMessage: "所选文件不是有效的品牌 Logo 图片（仅支持 PNG/JPG/JPEG）");
        }

        if (file.SizeBytes <= 0 || file.SizeBytes > FilePurpose.MaxAvatarBytes)
        {
            return new LogoValidationResult(false, ErrorMessage: "品牌 Logo 文件大小须在 1B 到 2MB 之间");
        }

        var brandResourceId = SystemSettingValidator.BrandLogoResourceId.ToString();
        var linkedElsewhere = await _dbContext.FileLinks
            .AsNoTracking()
            .AnyAsync(l => l.FileId == fileId
                && !(l.ResourceType == SystemSettingValidator.BrandLogoResourceType
                    && l.ResourceId == brandResourceId
                    && l.Purpose == SystemSettingValidator.BrandLogoPurpose), ct);
        if (linkedElsewhere)
        {
            return new LogoValidationResult(false, ErrorMessage: "该文件已被其他资源引用，请重新上传品牌 Logo");
        }

        return new LogoValidationResult(true, OwnerId: file.OwnerId);
    }

    private async Task UpdateBrandLogoLinkAsync(Guid linkOwnerId, Guid? nextLogoFileId, CancellationToken ct)
    {
        if (_fileReferences is null)
        {
            if (nextLogoFileId.HasValue)
            {
                throw ApiException.Conflict("FILE_STORAGE_DISABLED", "当前环境未启用文件服务，无法绑定品牌 Logo");
            }
            return;
        }

        Guid[] ids = nextLogoFileId.HasValue ? [nextLogoFileId.Value] : [];
        await _fileReferences.ReplaceAttachmentsAsync(linkOwnerId, BrandLogoResource, ids, ct);
    }

    private void UpsertSettingRow(
        Dictionary<string, SystemSetting> existingRows,
        SettingDefinition def,
        string normalizedValue,
        Guid actorUserId,
        DateTime utcNow)
    {
        if (existingRows.TryGetValue(def.Key, out var existing))
        {
            existing.Value = normalizedValue;
            existing.Description = def.Description;
            existing.UpdatedAtUtc = utcNow;
            existing.UpdatedById = actorUserId;
        }
        else
        {
            var created = new SystemSetting
            {
                Key = def.Key,
                Value = normalizedValue,
                Description = def.Description,
                UpdatedAtUtc = utcNow,
                UpdatedById = actorUserId
            };
            _dbContext.SystemSettings.Add(created);
            existingRows[def.Key] = created;
        }
    }

    private SettingGroupDto BuildGroupDto(
        string groupKey,
        int versionNumber,
        Dictionary<string, SystemSetting> saved)
    {
        var definitions = _settings.Groups[groupKey];
        var items = definitions.Select(def =>
        {
            var hasSaved = saved.TryGetValue(def.Key, out var entity);
            var resolved = def.Resolve(entity?.Value);
            return new GroupedSettingItemDto(
                def.Key,
                def.DisplayName ?? def.Key,
                resolved,
                def.DefaultValue,
                hasSaved ? "Saved" : "Default",
                def.ValueType,
                def.Description,
                def.AllowedRange,
                def.EffectiveTiming,
                def.IsPublic,
                entity?.UpdatedAtUtc);
        }).ToList();

        return new SettingGroupDto(
            groupKey,
            SystemSettingValidator.GetGroupDisplayName(groupKey),
            versionNumber,
            versionNumber.ToString(CultureInfo.InvariantCulture),
            items);
    }

    private static SettingRevisionDto MapRevisionDto(SettingRevision revision)
    {
        var values = string.IsNullOrWhiteSpace(revision.ValuesJson)
            ? new Dictionary<string, string?>(StringComparer.Ordinal)
            : JsonSerializer.Deserialize<Dictionary<string, string?>>(revision.ValuesJson)
                ?? new Dictionary<string, string?>(StringComparer.Ordinal);
        var diff = string.IsNullOrWhiteSpace(revision.DiffJson)
            ? []
            : JsonSerializer.Deserialize<List<SettingDiffEntry>>(revision.DiffJson) ?? [];

        return new SettingRevisionDto(
            revision.Id,
            revision.Group,
            revision.VersionNumber,
            values,
            diff,
            revision.Reason,
            revision.RestoredFromRevisionId,
            revision.ActorId,
            revision.ActorName,
            revision.TraceId,
            revision.CreatedAtUtc);
    }
}
