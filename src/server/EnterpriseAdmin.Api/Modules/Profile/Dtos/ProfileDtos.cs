using System.Text.Json;
using EnterpriseAdmin.Api.Modules.System.Contracts;

namespace EnterpriseAdmin.Api.Modules.Profile.Dtos;

public sealed record UserProfileDto(
    Guid Id,
    string UserName,
    string DisplayName,
    string? Email,
    Guid? DepartmentId,
    string? DepartmentName,
    string? PositionName,
    IReadOnlyList<string> Roles,
    Guid? AvatarFileId,
    string? AvatarUrl,
    Guid AvatarRowVersion,
    bool FileStorageEnabled,
    DateTime CreatedAtUtc);

public sealed record UpdateAvatarRequest(Guid FileId, Guid RowVersion);

public sealed record PreferenceGroupDto(
    string Group,
    int SchemaVersion,
    Guid? RowVersion,
    Dictionary<string, JsonElement> Overrides,
    Dictionary<string, JsonElement> Effective,
    DateTime? UpdatedAtUtc);

public sealed record UserPreferencesDto(
    SiteDefaultsDto SiteDefaults,
    PreferenceGroupDto Appearance,
    PreferenceGroupDto Locale,
    PreferenceGroupDto Home,
    PreferenceGroupDto Notifications,
    PreferenceGroupDto Tables);

public sealed record PatchPreferenceGroupRequest(
    Guid? RowVersion = null,
    bool ResetToDefault = false,
    Dictionary<string, JsonElement?>? Values = null);
