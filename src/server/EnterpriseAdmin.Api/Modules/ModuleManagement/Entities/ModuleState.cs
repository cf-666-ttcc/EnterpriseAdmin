using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Common.Modules;

namespace EnterpriseAdmin.Api.Modules.ModuleManagement.Entities;

public sealed class ModuleState : IVersionedEntity
{
    public string ModuleKey { get; set; } = string.Empty;
    public ModuleRuntimeStatus Status { get; set; } = ModuleRuntimeStatus.Enabled;
    public ModuleRuntimeStatus DesiredStatus { get; set; } = ModuleRuntimeStatus.Enabled;
    public string? Reason { get; set; }
    public string? DiagnosticsJson { get; set; }
    public Guid? UpdatedById { get; set; }
    public string? UpdatedByName { get; set; }
    public DateTime UpdatedAtUtc { get; set; }

    [global::System.ComponentModel.DataAnnotations.ConcurrencyCheck]
    public Guid RowVersion { get; set; } = Guid.NewGuid();

    public string ConcurrencyErrorCode => "MODULE_VERSION_CONFLICT";
    public string ConcurrencyErrorTitle => "模块状态已变更";
    public string ConcurrencyErrorDetail => "该模块运行状态已被其他人修改，请重新预览后再操作。";
}
