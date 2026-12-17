namespace EnterpriseAdmin.Api.Common.Modules;

public enum ModuleRuntimeStatus
{
    Enabled = 0,
    Draining = 1,
    Disabled = 2,
    PendingRestart = 3,
    ConfigError = 4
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
    Task<bool> IsEnabledAsync(string moduleKey, CancellationToken ct);
    Task OnModuleJobFinishedAsync(string jobType, CancellationToken ct);
}
