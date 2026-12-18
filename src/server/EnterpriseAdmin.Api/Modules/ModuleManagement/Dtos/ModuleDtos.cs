using EnterpriseAdmin.Api.Common.Modules;
using EnterpriseAdmin.Api.Common.OpenApi;

namespace EnterpriseAdmin.Api.Modules.ModuleManagement.Dtos;

public sealed record ModuleStatusDto(
    string Key,
    string Name,
    string Version,
    string? Description,
    bool IsRequired,
    bool RequiresRestart,
    [property: OpenApiStringEnum(typeof(ModuleRuntimeStatus))] string Status,
    [property: OpenApiStringEnum("Enabled", "Disabled")] string DesiredStatus,
    IReadOnlyList<string> Dependencies,
    IReadOnlyList<string> Dependents,
    int InFlightJobCount,
    int ActiveScheduleCount,
    bool ConfigHealthy,
    IReadOnlyList<string> Diagnostics,
    IReadOnlyList<string> AffectedMenus,
    IReadOnlyList<string> AffectedJobTypes,
    IReadOnlyList<string> AffectedCards,
    string? Reason,
    string? UpdatedByName,
    DateTime? UpdatedAtUtc,
    string? RowVersion);

public sealed record PreviewModuleStateRequest(
    [property: OpenApiStringEnum("Enabled", "Disabled")] string TargetState);

public sealed record ModuleStateChangePreviewDto(
    string ModuleKey,
    [property: OpenApiStringEnum(typeof(ModuleRuntimeStatus))] string CurrentState,
    [property: OpenApiStringEnum("Enabled", "Disabled")] string TargetState,
    bool CanExecute,
    IReadOnlyList<string> Blockers,
    IReadOnlyList<string> Warnings,
    int InFlightJobCount,
    int ActiveScheduleCount,
    bool WillDrain,
    bool WillRequireRestart,
    IReadOnlyList<string> AffectedMenus,
    IReadOnlyList<string> AffectedPermissions,
    IReadOnlyList<string> AffectedJobTypes,
    IReadOnlyList<string> AffectedCards,
    string? RowVersion);

public sealed record UpdateModuleStateRequest(
    [property: OpenApiStringEnum("Enabled", "Disabled")] string TargetState,
    string? RowVersion,
    string Reason);
