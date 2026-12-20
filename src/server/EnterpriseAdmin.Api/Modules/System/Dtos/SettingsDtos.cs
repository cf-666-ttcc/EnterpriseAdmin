using EnterpriseAdmin.Api.Common.OpenApi;

namespace EnterpriseAdmin.Api.Modules.System.Dtos;

public sealed record SystemSettingDto(
    string Key,
    string Value,
    string ValueType,
    string Description,
    DateTime? UpdatedAtUtc,
    string? RowVersion);

public sealed record UpdateSettingsRequest(
    IDictionary<string, string>? Settings,
    IDictionary<string, string?>? RowVersions = null);

public sealed record GroupedSettingItemDto(
    string Key,
    string DisplayName,
    string Value,
    string DefaultValue,
    [property: OpenApiStringEnum("Saved", "Default")] string Source,
    string ValueType,
    string? Description,
    string? AllowedRange,
    string? EffectiveTiming,
    bool IsPublic,
    DateTime? UpdatedAtUtc);

public sealed record SettingGroupDto(
    string Group,
    string DisplayName,
    int VersionNumber,
    string? RowVersion,
    IReadOnlyList<GroupedSettingItemDto> Items);

public sealed record PatchSettingGroupRequest(
    int ExpectedVersion,
    string Reason,
    Dictionary<string, string?> Values);

public sealed record SettingDiffEntry(
    string Key,
    string? OldValue,
    string? NewValue);

public sealed record SettingRevisionDto(
    Guid Id,
    string Group,
    int VersionNumber,
    Dictionary<string, string?> Values,
    IReadOnlyList<SettingDiffEntry> Diff,
    string Reason,
    Guid? RestoredFromRevisionId,
    Guid ActorId,
    string ActorName,
    string? TraceId,
    DateTime CreatedAtUtc);

public sealed record RestoreSettingRevisionRequest(
    int ExpectedVersion,
    string Reason);

public sealed record SettingHistoryFilters(
    string? Group = null,
    int? Page = null,
    int? PageSize = null);

public sealed record ClientIpInfoDto(
    string? ClientIp);

public sealed record RetentionTablePreviewDto(
    string TableKey,
    string DisplayName,
    int RetentionDays,
    DateTime CutoffUtc,
    long EligibleCount,
    DateTime? OldestRecordUtc);

public sealed record RetentionPreviewDto(
    bool CleanupEnabled,
    DateTime EvaluatedAtUtc,
    IReadOnlyList<RetentionTablePreviewDto> Tables);
