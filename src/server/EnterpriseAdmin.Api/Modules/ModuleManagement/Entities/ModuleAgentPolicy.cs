using EnterpriseAdmin.Api.Common.Errors;

namespace EnterpriseAdmin.Api.Modules.ModuleManagement.Entities;

public sealed class ModuleAgentPolicy : IVersionedEntity
{
    public string ModuleKey { get; set; } = string.Empty;
    public bool IsAiEnabled { get; set; } = true;
    public bool AllowReadTools { get; set; } = true;
    public bool AllowWriteTools { get; set; }
    public bool ForceApprovalForWriteTools { get; set; }
    public bool EnableCopilotEntry { get; set; } = true;
    public string? DefaultAgentSlug { get; set; }
    public string DisabledToolNamesJson { get; set; } = "[]";
    public string? PromptInstructions { get; set; }
    public string PromptInjectionMode { get; set; } = Common.Modules.ModuleAgentPromptInjectionModes.ActiveContextAndTools;
    public Guid? UpdatedById { get; set; }
    public string? UpdatedByName { get; set; }
    public DateTime UpdatedAtUtc { get; set; }

    [global::System.ComponentModel.DataAnnotations.ConcurrencyCheck]
    public Guid RowVersion { get; set; } = Guid.NewGuid();

    public string ConcurrencyErrorCode => "MODULE_AGENT_POLICY_VERSION_CONFLICT";
    public string ConcurrencyErrorTitle => "模块 AI 策略已变更";
    public string ConcurrencyErrorDetail => "该模块的 AI 能力配置已被其他会话修改，请刷新后重试。";
}
