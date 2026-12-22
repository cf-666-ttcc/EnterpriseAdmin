using EnterpriseAdmin.Api.Common.Errors;

namespace EnterpriseAdmin.Api.Modules.Agents.Entities;

public static class AgentProviderSources
{
    public const string Database = "db";
    public const string Environment = "env";
}

public sealed class AgentProviderRecord : IVersionedEntity
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string ProviderType { get; set; } = string.Empty;
    public string? Endpoint { get; set; }
    public string? EncryptedApiKey { get; set; }
    public string? ApiKeyMask { get; set; }
    public string? OrganizationId { get; set; }
    public string ModelsJson { get; set; } = "[]";
    public string DefaultModel { get; set; } = string.Empty;
    public int? RequestTimeoutSeconds { get; set; }
    public double? Temperature { get; set; }
    public int? MaxOutputTokens { get; set; }
    public int? ContextWindowTokens { get; set; }
    public bool IsEnabled { get; set; } = true;
    public bool IsDefault { get; set; }
    public int SortOrder { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
    public Guid RowVersion { get; set; } = Guid.NewGuid();

    public string ConcurrencyErrorCode => "AGENT_PROVIDER_VERSION_CONFLICT";
    public string ConcurrencyErrorTitle => "模型供应商配置已变更，请刷新后重试";
    public string ConcurrencyErrorDetail => "该模型供应商配置已在另一请求中更新，请刷新最新数据后再保存。";
}

public sealed class AgentSessionRecord : IVersionedEntity
{
    public Guid Id { get; set; }
    public Guid OwnerUserId { get; set; }
    public string AgentName { get; set; } = AgentsModule.OpsTroubleshooterAgentName;
    public string Title { get; set; } = string.Empty;

    /// <summary>
    /// Immutable binding to the database provider selected when the session was created.
    /// Null when bound to environment fallback or after the original DB provider was deleted (SET NULL).
    /// </summary>
    public Guid? ProviderId { get; set; }

    /// <summary>
    /// Origin of the pinned provider ("db" or "env"). Never mutated after session creation.
    /// </summary>
    public string ProviderSource { get; set; } = AgentProviderSources.Environment;

    public string? ProviderNameSnapshot { get; set; }
    public string? ProviderTypeSnapshot { get; set; }
    public string? EndpointHostSnapshot { get; set; }

    /// <summary>
    /// Serialized Microsoft.Agents.AI AgentSession state (via AIAgent.SerializeSessionAsync),
    /// allowing multi-turn conversations and pending HITL approvals to survive restarts.
    /// </summary>
    public string? SessionStateJson { get; set; }

    /// <summary>
    /// Serialized list of pending HITL tool approval requests awaiting user confirmation.
    /// </summary>
    public string? PendingApprovalsJson { get; set; }

    public string? ModelSnapshot { get; set; }
    public int MessageCount { get; set; }
    public long? LastContextTokens { get; set; }
    public Guid? ActiveLeafMessageId { get; set; }
    public string? LastFollowUpSuggestionsJson { get; set; }
    public DateTime? LastMessageAtUtc { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
    public Guid RowVersion { get; set; } = Guid.NewGuid();

    public AgentProviderRecord? Provider { get; set; }
    public ICollection<AgentMessageRecord> Messages { get; set; } = [];
    public ICollection<AgentSessionHistoryItemRecord> HistoryItems { get; set; } = [];

    public string ConcurrencyErrorCode => "AGENT_SESSION_VERSION_CONFLICT";
    public string ConcurrencyErrorTitle => "会话状态已变更，请刷新后重试";
    public string ConcurrencyErrorDetail => "该智能助手会话在另一请求中已更新，请刷新最新消息后再继续。";
}

public static class AgentMessageStatuses
{
    public const string Completed = "completed";
    public const string Cancelled = "cancelled";
    public const string ContentFilter = "content_filter";
    public const string Error = "error";
}

public sealed class AgentMessageRecord
{
    public Guid Id { get; set; }
    public Guid SessionId { get; set; }
    public Guid OwnerUserId { get; set; }
    public Guid? ParentMessageId { get; set; }
    public Guid? TurnId { get; set; }
    public string Role { get; set; } = "user";
    public string Content { get; set; } = string.Empty;
    public string Status { get; set; } = AgentMessageStatuses.Completed;
    public string? StatusDetailJson { get; set; }
    public string? TimingJson { get; set; }
    public string? ToolCallsJson { get; set; }
    public string? AttachmentsJson { get; set; }
    public string? ProviderNameSnapshot { get; set; }
    public string? ModelSnapshot { get; set; }
    public string TraceId { get; set; } = string.Empty;
    public long? InputTokens { get; set; }
    public long? OutputTokens { get; set; }
    public DateTime CreatedAtUtc { get; set; }

    public AgentSessionRecord? Session { get; set; }
}

public static class AgentMessageFeedbackRatings
{
    public const string Positive = "positive";
    public const string Negative = "negative";
}

public sealed class AgentMessageFeedbackRecord
{
    public Guid Id { get; set; }
    public Guid MessageId { get; set; }
    public Guid SessionId { get; set; }
    public Guid UserId { get; set; }
    public string Rating { get; set; } = AgentMessageFeedbackRatings.Positive;
    public string? Category { get; set; }
    public string? Comment { get; set; }
    public string AgentNameSnapshot { get; set; } = string.Empty;
    public string? ProviderNameSnapshot { get; set; }
    public string? ModelSnapshot { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }

    public AgentMessageRecord? Message { get; set; }
}

/// <summary>
/// Single-source PostgreSQL chat history backing row for Microsoft.Agents.AI <see cref="Microsoft.Agents.AI.ChatHistoryProvider"/>.
/// Stores full polymorphic ChatMessage payloads (including FunctionCall/FunctionResult/ToolApproval contents)
/// so AgentSession.StateBag stays lightweight and supports per-service-call persistence.
/// </summary>
public sealed class AgentSessionHistoryItemRecord
{
    public Guid Id { get; set; }
    public Guid SessionId { get; set; }
    public Guid? TurnId { get; set; }
    public int Sequence { get; set; }
    public string Role { get; set; } = string.Empty;
    public string SerializedMessageJson { get; set; } = "{}";
    public DateTime CreatedAtUtc { get; set; }

    public AgentSessionRecord? Session { get; set; }
}

public static class AgentAlertDiagnosisStatus
{
    public const string Pending = "Pending";
    public const string Running = "Running";
    public const string Succeeded = "Succeeded";
    public const string Failed = "Failed";
}

public sealed class AgentAlertDiagnosisRecord
{
    public Guid Id { get; set; }
    public Guid AlertIncidentId { get; set; }
    public string TriggerSource { get; set; } = "auto";
    public Guid? TriggeredByUserId { get; set; }
    public string? TriggeredByName { get; set; }
    public string Status { get; set; } = AgentAlertDiagnosisStatus.Pending;
    public Guid? ProviderId { get; set; }
    public string? ProviderNameSnapshot { get; set; }
    public string? ModelSnapshot { get; set; }
    public string? Summary { get; set; }
    public string? ProbableRootCause { get; set; }
    public string? Confidence { get; set; }
    public string? ReportJson { get; set; }
    public string? ErrorCode { get; set; }
    public string? ErrorMessage { get; set; }
    public long? InputTokens { get; set; }
    public long? OutputTokens { get; set; }
    public long? DurationMs { get; set; }
    public string TraceId { get; set; } = string.Empty;
    public DateTime CreatedAtUtc { get; set; }
    public DateTime? CompletedAtUtc { get; set; }
}

public sealed class AgentMcpServerRecord : IVersionedEntity
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Slug { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string TransportType { get; set; } = "StreamableHttp";
    public string Endpoint { get; set; } = string.Empty;
    public string AuthType { get; set; } = "None";
    public string? AuthHeaderName { get; set; }
    public string? EncryptedAuthSecret { get; set; }
    public string? AuthSecretMask { get; set; }
    public string AllowedToolsJson { get; set; } = "[]";
    public string ReadOnlyToolsJson { get; set; } = "[]";
    public bool RequireApprovalForAllTools { get; set; } = true;
    public string? RequiredPermission { get; set; }
    public int TimeoutSeconds { get; set; } = 30;
    public bool IsEnabled { get; set; } = true;
    public int SortOrder { get; set; }
    public string? LastDiscoveredToolsJson { get; set; }
    public DateTime? LastSyncedAtUtc { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
    public Guid RowVersion { get; set; } = Guid.NewGuid();

    public string ConcurrencyErrorCode => "AGENT_MCP_VERSION_CONFLICT";
    public string ConcurrencyErrorTitle => "MCP 工具服务配置已变更，请刷新后重试";
    public string ConcurrencyErrorDetail => "该 MCP 工具服务配置已在另一请求中更新，请刷新最新数据后再保存。";
}

public static class AgentOpsDigestStatus
{
    public const string Pending = "Pending";
    public const string Running = "Running";
    public const string Succeeded = "Succeeded";
    public const string Failed = "Failed";
}

public sealed class AgentOpsDigestRecord
{
    public Guid Id { get; set; }
    public string TriggerSource { get; set; } = "Manual";
    public Guid? TriggeredByUserId { get; set; }
    public string? TriggeredByName { get; set; }
    public string Status { get; set; } = AgentOpsDigestStatus.Pending;
    public Guid? ProviderId { get; set; }
    public string? ProviderNameSnapshot { get; set; }
    public string? ModelSnapshot { get; set; }
    public string Title { get; set; } = string.Empty;
    public string? ReportMarkdown { get; set; }
    public string? StageSummaryJson { get; set; }
    public string? ErrorCode { get; set; }
    public string? ErrorMessage { get; set; }
    public long? InputTokens { get; set; }
    public long? OutputTokens { get; set; }
    public long? DurationMs { get; set; }
    public string TraceId { get; set; } = string.Empty;
    public DateTime CreatedAtUtc { get; set; }
    public DateTime? CompletedAtUtc { get; set; }
}

public sealed class AgentSkillRecord : IVersionedEntity
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Slug { get; set; } = string.Empty;
    public string Category { get; set; } = "operations";
    public string Description { get; set; } = string.Empty;
    public string ContentMarkdown { get; set; } = string.Empty;
    public string? RequiredPermission { get; set; }
    public bool IsEnabled { get; set; } = true;
    public int SortOrder { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
    public Guid RowVersion { get; set; } = Guid.NewGuid();

    public string ConcurrencyErrorCode => "AGENT_SKILL_VERSION_CONFLICT";
    public string ConcurrencyErrorTitle => "运维手册（Runbook）配置已变更，请刷新后重试";
    public string ConcurrencyErrorDetail => "该运维手册已在另一请求中更新，请刷新最新数据后再保存。";
}

public static class AgentToolBindingModes
{
    public const string None = "None";
    public const string Selected = "Selected";
    public const string All = "All";
}

public static class AgentKnowledgeSearchModes
{
    public const string BeforeAIInvoke = "BeforeAIInvoke";
    public const string OnDemandFunctionCalling = "OnDemandFunctionCalling";
}

public sealed class AgentDefinitionRecord : IVersionedEntity
{
    public Guid Id { get; set; }
    public string Slug { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string Icon { get; set; } = "RobotOutlined";
    public string Category { get; set; } = "operations";
    public string? OwnerModuleKey { get; set; }
    public bool IsBuiltIn { get; set; }
    public bool IsEnabled { get; set; } = true;
    public int SortOrder { get; set; }
    public string? RequiredPermission { get; set; }
    public string SystemInstructions { get; set; } = string.Empty;
    public string SuggestedPromptsJson { get; set; } = "[]";
    public Guid? DefaultProviderId { get; set; }
    public string? DefaultModel { get; set; }
    public string? DefaultReasoningEffort { get; set; }
    public double? TemperatureOverride { get; set; }
    public int? MaxOutputTokensOverride { get; set; }
    public int? MaxToolRoundsOverride { get; set; }
    public string BuiltinToolMode { get; set; } = AgentToolBindingModes.Selected;
    public string AllowedBuiltinToolsJson { get; set; } = "[]";
    public string McpBindingMode { get; set; } = AgentToolBindingModes.None;
    public string AllowedMcpServerIdsJson { get; set; } = "[]";
    public string SkillBindingMode { get; set; } = AgentToolBindingModes.All;
    public string AllowedSkillIdsJson { get; set; } = "[]";
    public string KnowledgeBindingMode { get; set; } = AgentToolBindingModes.None;
    public string AllowedKnowledgeCollectionIdsJson { get; set; } = "[]";
    public string KnowledgeSearchMode { get; set; } = AgentKnowledgeSearchModes.BeforeAIInvoke;
    public string SubAgentSlugsJson { get; set; } = "[]";
    public bool AllowHistoricalKnowledgeRag { get; set; }
    public bool AllowLongTermMemory { get; set; } = true;
    public bool AllowTodoTracking { get; set; } = true;
    public bool AllowContextCompaction { get; set; } = true;
    public bool ForceApprovalForWriteTools { get; set; }
    public int CurrentVersion { get; set; } = 1;
    public DateTime CreatedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
    public Guid RowVersion { get; set; } = Guid.NewGuid();

    public AgentProviderRecord? DefaultProvider { get; set; }
    public ICollection<AgentDefinitionRevisionRecord> Revisions { get; set; } = [];

    public string ConcurrencyErrorCode => "AGENT_DEFINITION_VERSION_CONFLICT";
    public string ConcurrencyErrorTitle => "智能体配置已变更，请刷新后重试";
    public string ConcurrencyErrorDetail => "该智能体定义已在另一请求中更新，请刷新最新数据后再保存。";
}

public sealed class AgentDefinitionRevisionRecord
{
    public Guid Id { get; set; }
    public Guid AgentDefinitionId { get; set; }
    public int Version { get; set; }
    public string ChangeSummary { get; set; } = string.Empty;
    public string SnapshotJson { get; set; } = "{}";
    public Guid? OperatorUserId { get; set; }
    public string? OperatorName { get; set; }
    public DateTime CreatedAtUtc { get; set; }

    public AgentDefinitionRecord? AgentDefinition { get; set; }
}

public static class AgentBackgroundRunKinds
{
    public const string ChatTurn = "ChatTurn";
    public const string WorkflowRun = "WorkflowRun";
}

public static class AgentBackgroundRunStatuses
{
    public const string Queued = "Queued";
    public const string Running = "Running";
    public const string WaitingApproval = "WaitingApproval";
    public const string Completed = "Completed";
    public const string Failed = "Failed";
    public const string Cancelled = "Cancelled";

    public static bool IsTerminal(string status) =>
        string.Equals(status, Completed, StringComparison.Ordinal)
        || string.Equals(status, Failed, StringComparison.Ordinal)
        || string.Equals(status, Cancelled, StringComparison.Ordinal);

    public static bool IsActiveOrWaiting(string status) =>
        string.Equals(status, Queued, StringComparison.Ordinal)
        || string.Equals(status, Running, StringComparison.Ordinal)
        || string.Equals(status, WaitingApproval, StringComparison.Ordinal);
}

public sealed class AgentBackgroundRunRecord : IVersionedEntity
{
    public Guid Id { get; set; }
    public string RunKind { get; set; } = AgentBackgroundRunKinds.ChatTurn;
    public Guid? SessionId { get; set; }
    public Guid? WorkflowRunId { get; set; }
    public Guid UserId { get; set; }
    public string UserDisplayName { get; set; } = string.Empty;
    public string AgentName { get; set; } = string.Empty;
    public string Status { get; set; } = AgentBackgroundRunStatuses.Queued;
    public int LastEventSeq { get; set; }
    public string? ErrorCode { get; set; }
    public string? ErrorMessage { get; set; }
    public string TraceId { get; set; } = string.Empty;
    public DateTime CreatedAtUtc { get; set; }
    public DateTime? StartedAtUtc { get; set; }
    public DateTime? CompletedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
    public Guid RowVersion { get; set; } = Guid.NewGuid();

    public ICollection<AgentRunEventRecord> Events { get; set; } = [];

    public string ConcurrencyErrorCode => "AGENT_RUN_VERSION_CONFLICT";
    public string ConcurrencyErrorTitle => "后台运行状态已变更";
    public string ConcurrencyErrorDetail => "该后台运行记录已被其他请求更新，请刷新后重试。";
}

public sealed class AgentRunEventRecord
{
    public long Id { get; set; }
    public Guid RunId { get; set; }
    public int Seq { get; set; }
    public string EventType { get; set; } = string.Empty;
    public string PayloadJson { get; set; } = "{}";
    public DateTime CreatedAtUtc { get; set; }

    public AgentBackgroundRunRecord? Run { get; set; }
}

public sealed class AgentWorkflowDefinitionRecord : IVersionedEntity
{
    public Guid Id { get; set; }
    public string Slug { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string Pattern { get; set; } = "Sequential";
    public string DefinitionJson { get; set; } = "{}";
    public string? RequiredPermission { get; set; }
    public bool PublishAsAgent { get; set; }
    public bool IsBuiltIn { get; set; }
    public bool IsEnabled { get; set; } = true;
    public int SortOrder { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
    public Guid RowVersion { get; set; } = Guid.NewGuid();

    public ICollection<AgentWorkflowRunRecord> Runs { get; set; } = [];

    public string ConcurrencyErrorCode => "AGENT_WORKFLOW_VERSION_CONFLICT";
    public string ConcurrencyErrorTitle => "工作流配置已变更";
    public string ConcurrencyErrorDetail => "该多智能体工作流已被其他会话修改，请刷新后重试。";
}

public sealed class AgentWorkflowRunRecord : IVersionedEntity
{
    public Guid Id { get; set; }
    public Guid WorkflowId { get; set; }
    public string WorkflowSlug { get; set; } = string.Empty;
    public string WorkflowNameSnapshot { get; set; } = string.Empty;
    public string PatternSnapshot { get; set; } = "Sequential";
    public Guid UserId { get; set; }
    public string UserDisplayName { get; set; } = string.Empty;
    public string Prompt { get; set; } = string.Empty;
    public string Status { get; set; } = AgentBackgroundRunStatuses.Queued;
    public Guid? BackgroundRunId { get; set; }
    public Guid? ProviderId { get; set; }
    public string? ProviderNameSnapshot { get; set; }
    public string? ModelSnapshot { get; set; }
    public string? MermaidGraph { get; set; }
    public string StagesJson { get; set; } = "[]";
    public string? LedgersJson { get; set; }
    public string? PendingApprovalJson { get; set; }
    public string? LatestCheckpointId { get; set; }
    public string? FinalOutputMarkdown { get; set; }
    public long? TotalInputTokens { get; set; }
    public long? TotalOutputTokens { get; set; }
    public long? DurationMs { get; set; }
    public string TraceId { get; set; } = string.Empty;
    public string? ErrorCode { get; set; }
    public string? ErrorMessage { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime? CompletedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
    public Guid RowVersion { get; set; } = Guid.NewGuid();

    public AgentWorkflowDefinitionRecord? Workflow { get; set; }
    public ICollection<AgentWorkflowCheckpointRecord> Checkpoints { get; set; } = [];

    public string ConcurrencyErrorCode => "AGENT_WORKFLOW_RUN_VERSION_CONFLICT";
    public string ConcurrencyErrorTitle => "工作流运行状态已变更";
    public string ConcurrencyErrorDetail => "该工作流运行实例已在另一请求中更新，请刷新后重试。";
}

public sealed class AgentWorkflowCheckpointRecord
{
    public Guid Id { get; set; }
    public Guid WorkflowRunId { get; set; }
    public string CheckpointId { get; set; } = string.Empty;
    public string? ParentCheckpointId { get; set; }
    public int StepIndex { get; set; }
    public string? ExecutorId { get; set; }
    public string PayloadJson { get; set; } = "{}";
    public DateTime CreatedAtUtc { get; set; }

    public AgentWorkflowRunRecord? WorkflowRun { get; set; }
}

public static class AgentMemoryScopes
{
    public const string User = "User";
    public const string Shared = "Shared";
}

public static class AgentMemoryCategories
{
    public const string Preference = "Preference";
    public const string Fact = "Fact";
    public const string Procedure = "Procedure";
    public const string Constraint = "Constraint";
}

public sealed class AgentMemoryRecord : IVersionedEntity
{
    public Guid Id { get; set; }
    public string Scope { get; set; } = AgentMemoryScopes.User;
    public Guid? OwnerUserId { get; set; }
    public string? ModuleKey { get; set; }
    public string? RequiredPermission { get; set; }
    public string Category { get; set; } = AgentMemoryCategories.Fact;
    public string Content { get; set; } = string.Empty;
    public string Keywords { get; set; } = string.Empty;
    public Guid? SourceSessionId { get; set; }
    public int Importance { get; set; } = 3;
    public bool IsPinned { get; set; }
    public DateTime? LastAccessedAtUtc { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
    public Guid RowVersion { get; set; } = Guid.NewGuid();

    public string ConcurrencyErrorCode => "AGENT_MEMORY_VERSION_CONFLICT";
    public string ConcurrencyErrorTitle => "长期记忆条目已变更，请刷新后重试";
    public string ConcurrencyErrorDetail => "该长期记忆条目已在另一请求中更新，请刷新最新数据后再保存。";
}

public static class AgentGuardrailPhases
{
    public const string PreModelCall = "PreModelCall";
    public const string PostModelCall = "PostModelCall";
    public const string PreToolCall = "PreToolCall";
    public const string PostToolCall = "PostToolCall";
}

public static class AgentGuardrailVerdicts
{
    public const string AutoApprove = "AutoApprove";
    public const string RequireApproval = "RequireApproval";
    public const string Deny = "Deny";
    public const string Redact = "Redact";
}

public static class AgentGuardrailEnforcementModes
{
    public const string Enforce = "Enforce";
    public const string AuditOnly = "AuditOnly";
}

public sealed class AgentGuardrailRuleRecord : IVersionedEntity
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string Phase { get; set; } = AgentGuardrailPhases.PreToolCall;
    public string? TargetAgentSlug { get; set; }
    public string? ToolNamePattern { get; set; }
    public string ConditionJson { get; set; } = "{}";
    public string Verdict { get; set; } = AgentGuardrailVerdicts.RequireApproval;
    public string EnforcementMode { get; set; } = AgentGuardrailEnforcementModes.Enforce;
    public string? MessageTemplate { get; set; }
    public int Priority { get; set; } = 100;
    public bool IsBuiltIn { get; set; }
    public bool IsEnabled { get; set; } = true;
    public DateTime CreatedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
    public Guid RowVersion { get; set; } = Guid.NewGuid();

    public string ConcurrencyErrorCode => "AGENT_GUARDRAIL_VERSION_CONFLICT";
    public string ConcurrencyErrorTitle => "策略护栏规则已变更，请刷新后重试";
    public string ConcurrencyErrorDetail => "该策略护栏规则已在另一请求中更新，请刷新最新数据后再保存。";
}

public sealed class AgentGuardrailLogRecord
{
    public Guid Id { get; set; }
    public Guid? RuleId { get; set; }
    public string RuleNameSnapshot { get; set; } = string.Empty;
    public string Phase { get; set; } = string.Empty;
    public string Verdict { get; set; } = string.Empty;
    public string EnforcementMode { get; set; } = string.Empty;
    public bool WasEnforced { get; set; }
    public Guid? UserId { get; set; }
    public string? UserDisplayName { get; set; }
    public Guid? SessionId { get; set; }
    public string AgentName { get; set; } = string.Empty;
    public string? ToolName { get; set; }
    public string MatchedDetail { get; set; } = string.Empty;
    public string TraceId { get; set; } = string.Empty;
    public DateTime CreatedAtUtc { get; set; }
}
