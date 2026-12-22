using EnterpriseAdmin.Api.Common.Modules;
using EnterpriseAdmin.Api.Common.OpenApi;

namespace EnterpriseAdmin.Api.Modules.ModuleManagement.Dtos;

public sealed record ModuleAgentCapabilitySummaryDto(
    bool HasDeclaredCapabilities,
    bool IsAiEnabled,
    bool AllowReadTools,
    bool AllowWriteTools,
    bool ForceApprovalForWriteTools,
    bool EnableCopilotEntry,
    string? DefaultAgentSlug,
    int ReadToolCount,
    int WriteToolCount,
    int ActiveToolCount,
    int DisabledToolCount,
    int QuickActionCount,
    IReadOnlyList<string> BuiltInAgentSlugs,
    bool HasPromptGuidance = false,
    bool HasCustomPrompt = false,
    string PromptInjectionMode = ModuleAgentPromptInjectionModes.ActiveContextAndTools);

public sealed record ModuleAgentToolPolicyItemDto(
    string Name,
    string Category,
    string? RequiredPermission,
    bool IsWriteOperation,
    string? Description,
    bool IsDisabledByPolicy,
    bool IsEffectiveEnabled);

public sealed record ModuleAgentOptionDto(
    string Slug,
    string DisplayName,
    bool IsBuiltIn);

public sealed record ModuleAgentPolicyDto(
    string ModuleKey,
    string ModuleName,
    bool IsModuleEnabled,
    bool IsAgentsModuleEnabled,
    bool HasDeclaredCapabilities,
    bool IsAiEnabled,
    bool AllowReadTools,
    bool AllowWriteTools,
    bool ForceApprovalForWriteTools,
    bool EnableCopilotEntry,
    string? DefaultAgentSlug,
    IReadOnlyList<string> DisabledToolNames,
    IReadOnlyList<ModuleAgentToolPolicyItemDto> Tools,
    IReadOnlyList<string> BuiltInAgentSlugs,
    IReadOnlyList<ModuleAgentOptionDto> AvailableAgents,
    string? UpdatedByName,
    DateTime? UpdatedAtUtc,
    string? RowVersion,
    string? PromptInstructions = null,
    string? DefaultPromptGuidance = null,
    string PromptInjectionMode = ModuleAgentPromptInjectionModes.ActiveContextAndTools);

public sealed record UpdateModuleAgentPolicyRequest(
    bool IsAiEnabled,
    bool AllowReadTools,
    bool AllowWriteTools,
    bool ForceApprovalForWriteTools,
    bool EnableCopilotEntry,
    string? DefaultAgentSlug,
    IReadOnlyList<string>? DisabledToolNames,
    string? RowVersion,
    string? PromptInstructions = null,
    string? PromptInjectionMode = null);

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
    string? RowVersion,
    ModuleAgentCapabilitySummaryDto? AgentCapability = null);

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
    string? RowVersion,
    IReadOnlyList<string>? AffectedAgentTools = null,
    IReadOnlyList<string>? AffectedAgents = null);

public sealed record UpdateModuleStateRequest(
    [property: OpenApiStringEnum("Enabled", "Disabled")] string TargetState,
    string? RowVersion,
    string Reason);
