using System.Text;
using System.Text.Json;
using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Common.Files;
using EnterpriseAdmin.Api.Common.Identity;
using EnterpriseAdmin.Api.Common.Persistence;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Audit.Services;
using EnterpriseAdmin.Api.Modules.Profile.Domain;
using EnterpriseAdmin.Api.Modules.Profile.Dtos;
using EnterpriseAdmin.Api.Modules.Profile.Entities;
using EnterpriseAdmin.Api.Modules.System.Contracts;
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
    private readonly ISystemSettingsReader _settingsReader;
    private readonly IAuditWriter _auditWriter;
    private readonly IAvatarFileManager _avatarFiles;
    private readonly IProfileAccountAccess _accountAccess;
    private readonly IFileStorage? _fileStorage;
    private readonly TimeProvider _timeProvider;

    public ProfileService(
        AppDbContext dbContext,
        IAuthorizationScopeService authScope,
        ISystemSettingsReader settingsReader,
        IAuditWriter auditWriter,
        IAvatarFileManager avatarFiles,
        IProfileAccountAccess accountAccess,
        IFileStorage? fileStorage = null,
        TimeProvider? timeProvider = null)
    {
        _dbContext = dbContext;
        _authScope = authScope;
        _settingsReader = settingsReader;
        _auditWriter = auditWriter;
        _avatarFiles = avatarFiles;
        _accountAccess = accountAccess;
        _fileStorage = fileStorage;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public async Task<UserProfileDto> GetProfileAsync(Guid userId, CancellationToken ct)
    {
        var ctx = await _authScope.GetCurrentUserContextAsync(userId, ct);
        var user = await _accountAccess.GetProfileAsync(userId, ct)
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

    public async Task<UserProfileDto> UpdateAvatarAsync(UpdateAvatarCommand command, CancellationToken ct)
    {
        var userId = command.UserId;
        var request = command.Request;
        var traceId = command.TraceId;
        if (_fileStorage is null)
        {
            throw ApiException.Conflict("FILE_STORAGE_DISABLED", "当前环境未启用文件服务，无法上传头像");
        }

        var ctx = await _authScope.GetCurrentUserContextAsync(userId, ct);

        return await PostgresRetry.ExecuteSerializableAsync(_dbContext, async token =>
        {
            var utcNow = _timeProvider.GetUtcNow().UtcDateTime;
            var user = await _accountAccess.GetAvatarForUpdateAsync(userId, token)
                ?? throw ApiException.Unauthorized("ACCOUNT_INACTIVE", "账号已停用或会话已失效");

            if (user.AvatarRowVersion != request.RowVersion)
            {
                throw ApiException.Conflict("AVATAR_VERSION_CONFLICT", "头像已在其他会话中更新，请刷新后再保存");
            }

            var file = await _avatarFiles.FindActiveSourceAsync(userId, request.FileId, utcNow, token);
            if (file is null)
            {
                throw ApiException.BadRequest("AVATAR_FILE_INVALID", "头像文件不存在、不属于当前用户或已过期，请重新上传");
            }

            if (!ValidAvatarContentTypes.Contains(file.ContentType))
            {
                throw ApiException.BadRequest("AVATAR_FILE_TYPE_INVALID", "所选文件不是有效的头像图片");
            }

            var previousAvatarId = user.AvatarFileId;
            var linkChange = await _avatarFiles.ReplaceAsync(
                userId, userId, file.Id, utcNow, UnreferencedAvatarRetention, token);
            if (!linkChange.SourceValid)
            {
                throw ApiException.BadRequest("AVATAR_FILE_INVALID", "头像文件不存在、不属于当前用户或已过期，请重新上传");
            }
            var updatedRowVersion = await _accountAccess.SetAvatarAsync(userId, file.Id, request.RowVersion, utcNow, token)
                ?? throw ApiException.Conflict("AVATAR_VERSION_CONFLICT", "头像已在其他会话中更新，请刷新后再保存");

            _auditWriter.Stage(
                new global::EnterpriseAdmin.Api.Modules.Audit.Contracts.AuditEventCommand(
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
                    }
                )
            );

            await _dbContext.SaveChangesAsync(token);

            return new UserProfileDto(
                ctx.UserId,
                ctx.UserName,
                ctx.DisplayName,
                ctx.Email,
                ctx.DepartmentId,
                ctx.DepartmentName,
                user.PositionName,
                ctx.Roles,
                file.Id,
                FormatAvatarUrl(file.Id),
                updatedRowVersion,
                FileStorageEnabled: true,
                user.CreatedAtUtc);
        }, ct);
    }

    public async Task<UserProfileDto> DeleteAvatarAsync(DeleteAvatarCommand command, CancellationToken ct)
    {
        var userId = command.UserId;
        var rowVersion = command.RowVersion;
        var traceId = command.TraceId;
        var ctx = await _authScope.GetCurrentUserContextAsync(userId, ct);

        return await PostgresRetry.ExecuteSerializableAsync(_dbContext, async token =>
        {
            var utcNow = _timeProvider.GetUtcNow().UtcDateTime;
            var user = await _accountAccess.GetAvatarForUpdateAsync(userId, token)
                ?? throw ApiException.Unauthorized("ACCOUNT_INACTIVE", "账号已停用或会话已失效");

            if (user.AvatarRowVersion != rowVersion)
            {
                throw ApiException.Conflict("AVATAR_VERSION_CONFLICT", "头像已在其他会话中更新，请刷新后重试");
            }

            var previousAvatarId = user.AvatarFileId;
            var linkChange = await _avatarFiles.ReplaceAsync(
                userId, userId, fileId: null, utcNow, UnreferencedAvatarRetention, token);
            var updatedRowVersion = user.AvatarRowVersion;

            if (previousAvatarId.HasValue || linkChange.RemovedLinks > 0)
            {
                updatedRowVersion = await _accountAccess.SetAvatarAsync(userId, null, rowVersion, utcNow, token)
                    ?? throw ApiException.Conflict("AVATAR_VERSION_CONFLICT", "头像已在其他会话中更新，请刷新后再保存");

                _auditWriter.Stage(
                    new global::EnterpriseAdmin.Api.Modules.Audit.Contracts.AuditEventCommand(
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
                        }
                    )
                );

                await _dbContext.SaveChangesAsync(token);
            }

            return new UserProfileDto(
                ctx.UserId,
                ctx.UserName,
                ctx.DisplayName,
                ctx.Email,
                ctx.DepartmentId,
                ctx.DepartmentName,
                user.PositionName,
                ctx.Roles,
                null,
                null,
                updatedRowVersion,
                FileStorageEnabled: _fileStorage is not null,
                user.CreatedAtUtc);
        }, ct);
    }

    public async Task<UserPreferencesDto> GetPreferencesAsync(Guid userId, CancellationToken ct)
    {
        await _authScope.GetCurrentUserContextAsync(userId, ct);
        var (siteDefaults, brandPrimaryColor) = await _settingsReader.GetSiteDefaultsWithBrandAsync(ct);
        var preferenceDefaults = new ProfileSiteDefaults(
            siteDefaults.DefaultLocale,
            siteDefaults.DefaultTimezone,
            siteDefaults.DefaultDateFormat);
        var rows = await _dbContext.UserPreferences
            .AsNoTracking()
            .Where(p => p.UserId == userId)
            .ToDictionaryAsync(p => p.Group, StringComparer.Ordinal, ct);

        return new UserPreferencesDto(
            siteDefaults,
            PreferenceSchemaValidator.BuildGroupDto(GroupAppearance, rows.GetValueOrDefault(GroupAppearance), preferenceDefaults, brandPrimaryColor),
            PreferenceSchemaValidator.BuildGroupDto(GroupLocale, rows.GetValueOrDefault(GroupLocale), preferenceDefaults, brandPrimaryColor),
            PreferenceSchemaValidator.BuildGroupDto(GroupHome, rows.GetValueOrDefault(GroupHome), preferenceDefaults, brandPrimaryColor),
            PreferenceSchemaValidator.BuildGroupDto(GroupNotifications, rows.GetValueOrDefault(GroupNotifications), preferenceDefaults, brandPrimaryColor),
            PreferenceSchemaValidator.BuildGroupDto(GroupTables, rows.GetValueOrDefault(GroupTables), preferenceDefaults, brandPrimaryColor));
    }

    public async Task<PreferenceGroupDto> PatchPreferenceGroupAsync(
        PatchPreferenceGroupCommand command,
        CancellationToken ct)
    {
        var userId = command.UserId;
        var group = command.Group;
        var request = command.Request;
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

        var (siteDefaults, brandPrimaryColor) = await _settingsReader.GetSiteDefaultsWithBrandAsync(ct);
        var preferenceDefaults = new ProfileSiteDefaults(
            siteDefaults.DefaultLocale,
            siteDefaults.DefaultTimezone,
            siteDefaults.DefaultDateFormat);
        return PreferenceSchemaValidator.BuildGroupDto(normalizedGroup, existing, preferenceDefaults, brandPrimaryColor);
    }

    private static string? FormatAvatarUrl(Guid? avatarFileId) =>
        avatarFileId.HasValue ? $"/api/v1/files/{avatarFileId.Value}/preview" : null;
}
