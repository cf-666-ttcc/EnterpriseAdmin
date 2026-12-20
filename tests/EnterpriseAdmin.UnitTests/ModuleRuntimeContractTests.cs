using EnterpriseAdmin.Api.Common.Modules;

namespace EnterpriseAdmin.UnitTests;

public sealed class ModuleRuntimeContractTests
{
    [Theory]
    [InlineData(ModuleRuntimeStatus.Enabled, ModuleRuntimeStatus.Enabled, true)]
    [InlineData(ModuleRuntimeStatus.Draining, ModuleRuntimeStatus.Disabled, true)]
    [InlineData(ModuleRuntimeStatus.Disabled, ModuleRuntimeStatus.Disabled, false)]
    [InlineData(ModuleRuntimeStatus.PendingRestart, ModuleRuntimeStatus.Disabled, true)]
    [InlineData(ModuleRuntimeStatus.PendingRestart, ModuleRuntimeStatus.Enabled, false)]
    [InlineData(ModuleRuntimeStatus.ConfigError, ModuleRuntimeStatus.ConfigError, false)]
    public void Snapshot_availability_preserves_runtime_routing_semantics(
        ModuleRuntimeStatus status,
        ModuleRuntimeStatus desiredStatus,
        bool expected)
    {
        Assert.Equal(expected, new ModuleRuntimeSnapshot(status, desiredStatus).IsAvailable);
    }
}
