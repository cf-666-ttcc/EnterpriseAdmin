namespace EnterpriseAdmin.Api.Common.Modules;

public enum MenuType
{
    Directory = 0,
    Menu = 1,
    Button = 2
}

public enum ModuleRuntimeStatus
{
    Enabled = 0,
    Draining = 1,
    Disabled = 2,
    PendingRestart = 3,
    ConfigError = 4
}

public readonly record struct ModuleRuntimeSnapshot(
    ModuleRuntimeStatus Status,
    ModuleRuntimeStatus DesiredStatus)
{
    public bool IsAvailable => Status is ModuleRuntimeStatus.Enabled or ModuleRuntimeStatus.Draining
        || (Status == ModuleRuntimeStatus.PendingRestart && DesiredStatus == ModuleRuntimeStatus.Disabled);
}

[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class ModuleOwnerAttribute(string moduleKey) : Attribute
{
    public string ModuleKey { get; } = moduleKey;
}

public sealed record ModulePreconditionResult(
    bool Passed,
    string Code,
    string Message,
    bool IsWarning = false);

public interface IModulePreconditionCheck
{
    string ModuleKey { get; }
    Task<IReadOnlyList<ModulePreconditionResult>> EvaluateEnableAsync(CancellationToken ct);
}

public interface IModuleStateProvider
{
    Task<ModuleRuntimeStatus> GetStatusAsync(string moduleKey, CancellationToken ct);
    Task<IReadOnlyDictionary<string, ModuleRuntimeStatus>> GetAllStatusesAsync(CancellationToken ct);
    Task<IReadOnlyDictionary<string, ModuleRuntimeSnapshot>> GetAllRuntimeSnapshotsAsync(CancellationToken ct);
    Task<bool> IsEnabledAsync(string moduleKey, CancellationToken ct);
}

public static class ModuleAgentPromptInjectionModes
{
    public const string ActiveContextAndTools = "ActiveContextAndTools";
    public const string PageContextOnly = "PageContextOnly";
    public const string Disabled = "Disabled";

    public static bool IsValid(string? mode) =>
        string.Equals(mode, ActiveContextAndTools, StringComparison.Ordinal)
        || string.Equals(mode, PageContextOnly, StringComparison.Ordinal)
        || string.Equals(mode, Disabled, StringComparison.Ordinal);
}

public sealed record ModuleAgentPolicySnapshot(
    string ModuleKey,
    bool IsAiEnabled,
    bool AllowReadTools,
    bool AllowWriteTools,
    bool ForceApprovalForWriteTools,
    bool EnableCopilotEntry,
    string? DefaultAgentSlug,
    IReadOnlyList<string> DisabledToolNames,
    bool IsPersisted,
    string? UpdatedByName = null,
    DateTime? UpdatedAtUtc = null,
    string? RowVersion = null,
    string? PromptInstructions = null,
    string PromptInjectionMode = ModuleAgentPromptInjectionModes.ActiveContextAndTools);

public readonly record struct ModuleAgentToolDecision(
    bool Allowed,
    bool ForceApproval,
    string? BlockedReason);

public interface IModuleAgentPolicyProvider
{
    Task<ModuleAgentPolicySnapshot> GetPolicyAsync(string moduleKey, CancellationToken ct);
    Task<IReadOnlyDictionary<string, ModuleAgentPolicySnapshot>> GetAllPoliciesAsync(CancellationToken ct);
    Task<ModuleAgentToolDecision> EvaluateToolAccessAsync(
        string moduleKey,
        string toolName,
        bool isWriteOperation,
        CancellationToken ct);
}
