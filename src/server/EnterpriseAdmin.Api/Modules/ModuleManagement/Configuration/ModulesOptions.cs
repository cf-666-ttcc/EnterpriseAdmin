namespace EnterpriseAdmin.Api.Modules.ModuleManagement.Configuration;

public sealed class ModulesOptions
{
    public const string SectionName = "Modules";

    /// <summary>
    /// Optional configuration override listing module keys that require a host restart
    /// to complete state transitions (merged with ModuleManifest.RequiresRestart).
    /// Supports both string[] (Modules:RequireRestartKeys:0=schedules) and comma-separated string
    /// (Modules:RequireRestartKeys="schedules,transfers").
    /// </summary>
    public string[] RequireRestartKeys { get; set; } = [];

    public bool RequiresRestart(ModuleManifest manifest) =>
        manifest.RequiresRestart
        || RequireRestartKeys
            .SelectMany(raw => raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            .Contains(manifest.Key, StringComparer.OrdinalIgnoreCase);
}
