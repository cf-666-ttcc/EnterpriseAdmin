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
