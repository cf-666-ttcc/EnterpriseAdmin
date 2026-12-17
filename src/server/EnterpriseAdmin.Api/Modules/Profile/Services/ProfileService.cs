using System.Text;
using System.Text.Json;
using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Common.Persistence;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Audit.Services;
using EnterpriseAdmin.Api.Modules.Jobs.Contracts;
using EnterpriseAdmin.Api.Modules.Jobs.Entities;
using EnterpriseAdmin.Api.Modules.Jobs.Services;
using EnterpriseAdmin.Api.Modules.Permissions.Services;
using EnterpriseAdmin.Api.Modules.Profile.Domain;
using EnterpriseAdmin.Api.Modules.Profile.Dtos;
using EnterpriseAdmin.Api.Modules.Profile.Entities;
using EnterpriseAdmin.Api.Modules.System.Domain;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.Api.Modules.Profile.Services;

public sealed class ProfileService
{
    public const string AvatarResourceType = "UserAvatar";
    public const string AvatarPurpose = FilePurpose.Avatar;
    public const string GroupAppearance = PreferenceSchemaValidator.GroupAppearance;
    public const string GroupLocale = PreferenceSchemaValidator.GroupLocale;
    public const string GroupHome = PreferenceSchemaValidator.GroupHome;
    public const string GroupNotifications = PreferenceSchemaValidator.GroupNotifications;
    public const string GroupTables = PreferenceSchemaValidator.GroupTables;
    public const int CurrentSchemaVersion = PreferenceSchemaValidator.CurrentSchemaVersion;
    public const int MaxTablePreferenceEntries = PreferenceSchemaValidator.MaxTablePreferenceEntries;
    public const int MaxPreferenceJsonBytes = PreferenceSchemaValidator.MaxPreferenceJsonBytes;

    private static readonly HashSet<string> ValidAvatarContentTypes = new(
        ["image/png", "image/jpeg"],
        StringComparer.OrdinalIgnoreCase);

    private static readonly TimeSpan UnreferencedAvatarRetention = TimeSpan.FromHours(24);

    private readonly AppDbContext _dbContext;
    private readonly IAuthorizationScopeService _authScope;
    private readonly SystemSettingValidator _settings;
    private readonly IAuditWriter _auditWriter;
    private readonly IFileStorage? _fileStorage;
    private readonly TimeProvider _timeProvider;

    public ProfileService(
        AppDbContext dbContext,
        IAuthorizationScopeService authScope,
        SystemSettingValidator settings,
        IAuditWriter auditWriter,
        IFileStorage? fileStorage = null,
        TimeProvider? timeProvider = null)
    {
        _dbContext = dbContext;
        _authScope = authScope;
        _settings = settings;
        _auditWriter = auditWriter;
        _fileStorage = fileStorage;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public async Task<UserProfileDto> GetProfileAsync(Guid userId, CancellationToken ct)
    {
        var ctx = await _authScope.GetCurrentUserContextAsync(userId, ct);
        var user = await _dbContext.Users
            .AsNoTracking()
            .Where(u => u.Id == userId)
            .Select(u => new
            {
                u.AvatarFileId,
                u.AvatarRowVersion,
                u.CreatedAtUtc,
                PositionName = u.Position != null ? u.Position.Name : null
            })
            .SingleOrDefaultAsync(ct)
            ?? throw ApiException.Unauthorized("ACCOUNT_INACTIVE", "账号已停用或会话已失效");

        return new UserProfileDto(
            ctx.UserId,
            ctx.UserName,
            ctx.DisplayName,
            ctx.Email,
            ctx.DepartmentId,
            ctx.DepartmentName,
            user.PositionName,
            ctx.Roles,
            user.AvatarFileId,
            FormatAvatarUrl(user.AvatarFileId),
            user.AvatarRowVersion,
            FileStorageEnabled: _fileStorage is not null,
            user.CreatedAtUtc);
    }

    public async Task<UserProfileDto> UpdateAvatarAsync(Guid userId, UpdateAvatarRequest request, string traceId, CancellationToken ct)
    {
        if (_fileStorage is null)
        {
            throw ApiException.Conflict("FILE_STORAGE_DISABLED", "当前环境未启用文件服务，无法上传头像");
        }

        var ctx = await _authScope.GetCurrentUserContextAsync(userId, ct);

        return await PostgresRetry.ExecuteSerializableAsync(_dbContext, async token =>
        {
            var utcNow = _timeProvider.GetUtcNow().UtcDateTime;
            var user = await _dbContext.Users.FirstOrDefaultAsync(u => u.Id == userId && u.IsActive, token)
                ?? throw ApiException.Unauthorized("ACCOUNT_INACTIVE", "账号已停用或会话已失效");

            if (user.AvatarRowVersion != request.RowVersion)
            {
                throw ApiException.Conflict("AVATAR_VERSION_CONFLICT", "头像已在其他会话中更新，请刷新后再保存");
            }

            var file = await _dbContext.Files.FirstOrDefaultAsync(f => f.Id == request.FileId, token);
            if (file is null
                || file.OwnerId != userId
                || !string.Equals(file.Status, "Active", StringComparison.OrdinalIgnoreCase)
                || (file.ExpiresAtUtc.HasValue && file.ExpiresAtUtc.Value <= utcNow))
            {
                throw ApiException.BadRequest("AVATAR_FILE_INVALID", "头像文件不存在、不属于当前用户或已过期，请重新上传");
            }

            if (!string.Equals(file.Purpose, AvatarPurpose, StringComparison.OrdinalIgnoreCase)
                || !ValidAvatarContentTypes.Contains(file.ContentType))
            {
                throw ApiException.BadRequest("AVATAR_FILE_TYPE_INVALID", "所选文件不是有效的头像图片");
            }

            var previousAvatarId = user.AvatarFileId;
            var resourceId = userId.ToString();
            var existingLinks = await _dbContext.FileLinks
                .Where(l => l.ResourceType == AvatarResourceType && l.ResourceId == resourceId && l.Purpose == AvatarPurpose)
                .ToListAsync(token);

            var alreadyLinked = existingLinks.Any(l => l.FileId == file.Id);
            var obsoleteLinks = existingLinks.Where(l => l.FileId != file.Id).ToList();
            if (obsoleteLinks.Count > 0)
            {
                _dbContext.FileLinks.RemoveRange(obsoleteLinks);
            }

            if (!alreadyLinked)
            {
                _dbContext.FileLinks.Add(new FileLink
                {
                    Id = Guid.CreateVersion7(),
                    FileId = file.Id,
                    ResourceType = AvatarResourceType,
                    ResourceId = resourceId,
                    Purpose = AvatarPurpose,
                    CreatedById = userId,
                    CreatedAtUtc = utcNow
                });
            }

            // Referenced avatars remain active until replaced or removed.
            file.ExpiresAtUtc = null;
            user.AvatarFileId = file.Id;
            user.AvatarRowVersion = Guid.NewGuid();
            user.UpdatedAtUtc = utcNow;

            await ScheduleUnlinkedFilesForCleanupAsync(obsoleteLinks.Select(l => l.FileId), utcNow, token);

            _auditWriter.Stage(
                userId,
                ctx.DisplayName,
                "me.avatar.update",
                "User",
                userId.ToString(),
                "Success",
                traceId,
                new Dictionary<string, object?>
                {
                    ["avatarFileId"] = file.Id,
                    ["previousAvatarFileId"] = previousAvatarId
                });

            await _dbContext.SaveChangesAsync(token);

            var positionName = user.PositionId.HasValue
                ? await _dbContext.Positions.AsNoTracking()
                    .Where(p => p.Id == user.PositionId.Value)
                    .Select(p => p.Name)
                    .FirstOrDefaultAsync(token)
                : null;

            return new UserProfileDto(
                ctx.UserId,
                ctx.UserName,
                ctx.DisplayName,
                ctx.Email,
                ctx.DepartmentId,
                ctx.DepartmentName,
                positionName,
                ctx.Roles,
                user.AvatarFileId,
                FormatAvatarUrl(user.AvatarFileId),
                user.AvatarRowVersion,
                FileStorageEnabled: true,
                user.CreatedAtUtc);
        }, ct);
    }

    public async Task<UserProfileDto> DeleteAvatarAsync(Guid userId, Guid rowVersion, string traceId, CancellationToken ct)
    {
        var ctx = await _authScope.GetCurrentUserContextAsync(userId, ct);

        return await PostgresRetry.ExecuteSerializableAsync(_dbContext, async token =>
        {
            var utcNow = _timeProvider.GetUtcNow().UtcDateTime;
            var user = await _dbContext.Users.FirstOrDefaultAsync(u => u.Id == userId && u.IsActive, token)
                ?? throw ApiException.Unauthorized("ACCOUNT_INACTIVE", "账号已停用或会话已失效");

            if (user.AvatarRowVersion != rowVersion)
            {
                throw ApiException.Conflict("AVATAR_VERSION_CONFLICT", "头像已在其他会话中更新，请刷新后重试");
            }

            var previousAvatarId = user.AvatarFileId;
            var resourceId = userId.ToString();
            var existingLinks = await _dbContext.FileLinks
                .Where(l => l.ResourceType == AvatarResourceType && l.ResourceId == resourceId && l.Purpose == AvatarPurpose)
                .ToListAsync(token);

            if (existingLinks.Count > 0)
            {
                _dbContext.FileLinks.RemoveRange(existingLinks);
                await ScheduleUnlinkedFilesForCleanupAsync(existingLinks.Select(l => l.FileId), utcNow, token);
            }

            if (previousAvatarId.HasValue || existingLinks.Count > 0)
            {
                user.AvatarFileId = null;
                user.AvatarRowVersion = Guid.NewGuid();
                user.UpdatedAtUtc = utcNow;

                _auditWriter.Stage(
                    userId,
                    ctx.DisplayName,
                    "me.avatar.delete",
                    "User",
                    userId.ToString(),
                    "Success",
                    traceId,
                    new Dictionary<string, object?>
                    {
                        ["previousAvatarFileId"] = previousAvatarId
                    });

                await _dbContext.SaveChangesAsync(token);
            }

            var positionName = user.PositionId.HasValue
                ? await _dbContext.Positions.AsNoTracking()
                    .Where(p => p.Id == user.PositionId.Value)
                    .Select(p => p.Name)
                    .FirstOrDefaultAsync(token)
                : null;

            return new UserProfileDto(
                ctx.UserId,
                ctx.UserName,
                ctx.DisplayName,
                ctx.Email,
                ctx.DepartmentId,
                ctx.DepartmentName,
                positionName,
                ctx.Roles,
                user.AvatarFileId,
                FormatAvatarUrl(user.AvatarFileId),
                user.AvatarRowVersion,
                FileStorageEnabled: _fileStorage is not null,
                user.CreatedAtUtc);
        }, ct);
    }

    public async Task<UserPreferencesDto> GetPreferencesAsync(Guid userId, CancellationToken ct)
    {
        await _authScope.GetCurrentUserContextAsync(userId, ct);
        var (siteDefaults, brandPrimaryColor) = await _settings.GetSiteDefaultsWithBrandAsync(_dbContext, ct);
        var rows = await _dbContext.UserPreferences
            .AsNoTracking()
            .Where(p => p.UserId == userId)
            .ToDictionaryAsync(p => p.Group, StringComparer.Ordinal, ct);

        return new UserPreferencesDto(
            siteDefaults,
            PreferenceSchemaValidator.BuildGroupDto(GroupAppearance, rows.GetValueOrDefault(GroupAppearance), siteDefaults, brandPrimaryColor),
            PreferenceSchemaValidator.BuildGroupDto(GroupLocale, rows.GetValueOrDefault(GroupLocale), siteDefaults, brandPrimaryColor),
            PreferenceSchemaValidator.BuildGroupDto(GroupHome, rows.GetValueOrDefault(GroupHome), siteDefaults, brandPrimaryColor),
            PreferenceSchemaValidator.BuildGroupDto(GroupNotifications, rows.GetValueOrDefault(GroupNotifications), siteDefaults, brandPrimaryColor),
            PreferenceSchemaValidator.BuildGroupDto(GroupTables, rows.GetValueOrDefault(GroupTables), siteDefaults, brandPrimaryColor));
    }

    public async Task<PreferenceGroupDto> PatchPreferenceGroupAsync(
        Guid userId,
        string group,
        PatchPreferenceGroupRequest request,
        CancellationToken ct)
    {
        await _authScope.GetCurrentUserContextAsync(userId, ct);
        var normalizedGroup = group.Trim().ToLowerInvariant();
        if (!PreferenceSchemaValidator.IsValidGroup(normalizedGroup))
        {
            throw ApiException.BadRequest("INVALID_PREFERENCE_GROUP", $"不支持的偏好分组：{group}");
        }

        var existing = await _dbContext.UserPreferences
            .FirstOrDefaultAsync(p => p.UserId == userId && p.Group == normalizedGroup, ct);

        if (existing is null)
        {
            if (request.RowVersion.HasValue)
            {
                throw ApiException.Conflict("PREFERENCE_VERSION_CONFLICT", "个人偏好已变更，请重新加载后再保存");
            }
        }
        else if (!request.RowVersion.HasValue || existing.RowVersion != request.RowVersion.Value)
        {
            throw ApiException.Conflict("PREFERENCE_VERSION_CONFLICT", "该分组偏好已在其他设备或会话中被修改，请重新加载后再保存");
        }

        var nextOverrides = request.ResetToDefault
            ? new Dictionary<string, JsonElement>(StringComparer.Ordinal)
            : PreferenceSchemaValidator.ParseStoredOverrides(existing?.ValuesJson);

        if (!request.ResetToDefault && request.Values is not null)
        {
            var validationErrors = new Dictionary<string, string[]>(StringComparer.Ordinal);
            foreach (var (key, rawElement) in request.Values)
            {
                if (!rawElement.HasValue || rawElement.Value.ValueKind == JsonValueKind.Null)
                {
                    // Explicit null clears the personal override so this field falls back to site/framework defaults.
                    if (!PreferenceSchemaValidator.IsSupportedKey(normalizedGroup, key))
                    {
                        validationErrors[key] = [$"分组 {normalizedGroup} 不支持配置项 {key}"];
                        continue;
                    }
                    nextOverrides.Remove(key);
                    continue;
                }

                if (!PreferenceSchemaValidator.TryValidateField(normalizedGroup, key, rawElement.Value, out var normalized, out var errorMessage))
                {
                    validationErrors[key] = [errorMessage!];
                    continue;
                }

                nextOverrides[key] = normalized;
            }

            if (validationErrors.Count > 0)
            {
                throw ApiException.BadRequest("VALIDATION_ERROR", "偏好参数校验失败", validationErrors);
            }
        }

        if (normalizedGroup == GroupTables && nextOverrides.Count > MaxTablePreferenceEntries)
        {
            throw ApiException.BadRequest("VALIDATION_ERROR", $"表格偏好配置项不能超过 {MaxTablePreferenceEntries} 个");
        }

        var utcNow = _timeProvider.GetUtcNow().UtcDateTime;
        var serialized = JsonSerializer.Serialize(nextOverrides);
        if (Encoding.UTF8.GetByteCount(serialized) > MaxPreferenceJsonBytes)
        {
            throw ApiException.BadRequest("VALIDATION_ERROR", $"偏好配置总大小不能超过 {MaxPreferenceJsonBytes / 1024}KB");
        }
        if (existing is null)
        {
            existing = new UserPreference
            {
                Id = Guid.CreateVersion7(),
                UserId = userId,
                Group = normalizedGroup,
                SchemaVersion = CurrentSchemaVersion,
                ValuesJson = serialized,
                RowVersion = Guid.NewGuid(),
                CreatedAtUtc = utcNow,
                UpdatedAtUtc = utcNow
            };
            _dbContext.UserPreferences.Add(existing);
        }
        else
        {
            existing.SchemaVersion = CurrentSchemaVersion;
            existing.ValuesJson = serialized;
            existing.RowVersion = Guid.NewGuid();
            existing.UpdatedAtUtc = utcNow;
        }

        await _dbContext.SaveChangesAsync(ct);

        var (siteDefaults, brandPrimaryColor) = await _settings.GetSiteDefaultsWithBrandAsync(_dbContext, ct);
        return PreferenceSchemaValidator.BuildGroupDto(normalizedGroup, existing, siteDefaults, brandPrimaryColor);
    }

    private async Task ScheduleUnlinkedFilesForCleanupAsync(
        IEnumerable<Guid> candidateFileIds,
        DateTime utcNow,
        CancellationToken ct)
    {
        var ids = candidateFileIds.Distinct().ToList();
        if (ids.Count == 0)
        {
            return;
        }

        // Only schedule files that have no other active links remaining.
        var removedIds = _dbContext.ChangeTracker.Entries<FileLink>()
            .Where(e => e.State == EntityState.Deleted)
            .Select(e => e.Entity.Id)
            .ToHashSet();

        var remainingLinked = await _dbContext.FileLinks
            .AsNoTracking()
            .Where(l => ids.Contains(l.FileId) && !removedIds.Contains(l.Id))
            .Select(l => l.FileId)
            .Distinct()
            .ToHashSetAsync(ct);

        var unlinkedIds = ids.Where(id => !remainingLinked.Contains(id)).ToList();
        if (unlinkedIds.Count == 0)
        {
            return;
        }

        var files = await _dbContext.Files.Where(f => unlinkedIds.Contains(f.Id)).ToListAsync(ct);
        var expiresAt = utcNow.Add(UnreferencedAvatarRetention);
        foreach (var file in files)
        {
            if (file.ExpiresAtUtc is null || file.ExpiresAtUtc > expiresAt)
            {
                file.ExpiresAtUtc = expiresAt;
            }
        }
    }

    private static string? FormatAvatarUrl(Guid? avatarFileId) =>
        avatarFileId.HasValue ? $"/api/v1/files/{avatarFileId.Value}/preview" : null;
}
