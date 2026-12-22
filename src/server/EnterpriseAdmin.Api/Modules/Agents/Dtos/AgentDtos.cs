using System.ComponentModel.DataAnnotations;

namespace EnterpriseAdmin.Api.Modules.Agents.Dtos;

public sealed record AgentToolInfoDto(
    string Name,
    string Description,
    string? RequiredPermission,
    bool RequiresApproval,
    string Category,
    string Source = "builtin");

public sealed record AgentCatalogItemDto(
    string Name,
    string DisplayName,
    string Description,
    IReadOnlyList<string> SuggestedPrompts,
    IReadOnlyList<AgentToolInfoDto> AvailableTools,
    string Icon = "RobotOutlined",
    string Category = "operations",
    bool IsBuiltIn = true,
    Guid? DefaultProviderId = null,
    string? DefaultModel = null,
    string? DefaultReasoningEffort = null,
    IReadOnlyList<string>? SubAgentSlugs = null,
    bool IsWorkflowAgent = false,
    string? WorkflowPattern = null);

public sealed record AgentProviderOptionDto(
    Guid Id,
    string Name,
    string ProviderType,
    string? EndpointHost,
    string DefaultModel,
    IReadOnlyList<string> Models,
    bool IsDefault,
    int? ContextWindowTokens);

public sealed record AgentProviderDto(
    Guid Id,
    string Name,
    string ProviderType,
    string? Endpoint,
    string? EndpointHost,
    bool HasApiKey,
    string? ApiKeyMask,
    string? OrganizationId,
    IReadOnlyList<string> Models,
    string DefaultModel,
    int? RequestTimeoutSeconds,
    double? Temperature,
    int? MaxOutputTokens,
    int? ContextWindowTokens,
    bool IsEnabled,
    bool IsDefault,
    int SortOrder,
    DateTime CreatedAtUtc,
    DateTime UpdatedAtUtc,
    string RowVersion);

public sealed record CreateAgentProviderRequest(
    [Required, StringLength(100, MinimumLength = 1)] string Name,
    [Required, StringLength(32, MinimumLength = 1)] string ProviderType,
    [StringLength(500)] string? Endpoint,
    [StringLength(512)] string? ApiKey,
    [StringLength(128)] string? OrganizationId,
    [Required, MinLength(1), MaxLength(50)] IReadOnlyList<string> Models,
    [Required, StringLength(128, MinimumLength = 1)] string DefaultModel,
    [Range(10, 600)] int? RequestTimeoutSeconds = null,
    [Range(0.0, 2.0)] double? Temperature = null,
    [Range(128, 32768)] int? MaxOutputTokens = null,
    [Range(4096, 2000000)] int? ContextWindowTokens = null,
    bool IsEnabled = true,
    bool IsDefault = false,
    int SortOrder = 0);

public sealed record UpdateAgentProviderRequest(
    [Required, StringLength(100, MinimumLength = 1)] string Name,
    [Required, StringLength(32, MinimumLength = 1)] string ProviderType,
    [StringLength(500)] string? Endpoint,
    [StringLength(512)] string? ApiKey,
    bool ClearApiKey,
    [StringLength(128)] string? OrganizationId,
    [Required, MinLength(1), MaxLength(50)] IReadOnlyList<string> Models,
    [Required, StringLength(128, MinimumLength = 1)] string DefaultModel,
    [Range(10, 600)] int? RequestTimeoutSeconds,
    [Range(0.0, 2.0)] double? Temperature,
    [Range(128, 32768)] int? MaxOutputTokens,
    [Range(4096, 2000000)] int? ContextWindowTokens,
    bool IsEnabled,
    bool IsDefault,
    int SortOrder,
    [Required] string RowVersion);

public sealed record SetDefaultAgentProviderRequest(
    [Required] string RowVersion);

public sealed record TestAgentProviderRequest(
    [StringLength(128)] string? Model = null);

public sealed record TestAgentProviderResponseDto(
    bool Succeeded,
    string Model,
    string? EndpointHost,
    long LatencyMs,
    string Message,
    string? ErrorCode);

public sealed record DiscoverAgentProviderModelsRequest(
    Guid? ProviderId,
    [Required, StringLength(32, MinimumLength = 1)] string ProviderType,
    [StringLength(500)] string? Endpoint = null,
    [StringLength(512)] string? ApiKey = null,
    [StringLength(128)] string? OrganizationId = null);

public sealed record DiscoverAgentProviderModelsResponseDto(
    bool Succeeded,
    string? EndpointHost,
    long LatencyMs,
    IReadOnlyList<string> Models,
    string Message,
    string? ErrorCode);

public sealed record AgentTodoItemDto(
    int Id,
    string Title,
    string? Description,
    bool IsComplete);

public sealed record AgentPageContextDto(
    [StringLength(64)] string? ModuleKey = null,
    [StringLength(200)] string? RoutePath = null,
    [StringLength(64)] string? EntityType = null,
    [StringLength(128)] string? EntityId = null,
    [StringLength(200)] string? TitleHint = null);

public sealed record AgentModuleCopilotPolicyDto(
    string ModuleKey,
    bool IsAiEnabled,
    bool EnableCopilotEntry,
    string? DefaultAgentSlug);

public sealed record AgentQuickActionDto(
    string ModuleKey,
    string Code,
    string TitleKey,
    string TargetRoutePattern,
    string DefaultAgentSlug,
    string PromptTemplate,
    bool AutoSend);

public sealed record AgentSkillSummaryDto(
    string Slug,
    string Name,
    string Category,
    string Description);

public sealed record AgentFollowUpSuggestionDto(
    string Title,
    string Prompt);

public sealed record AgentMessageStatusDetailDto(
    string? RuleId,
    string? RuleName,
    string? Phase,
    string? Message);

public sealed record AgentMessageTimingDto(
    long? TtftMs,
    long? TotalDurationMs,
    double? TokensPerSecond);

public sealed record AgentMessageFeedbackDto(
    string Rating,
    string? Category,
    string? Comment,
    DateTime UpdatedAtUtc);

public sealed record AgentBranchNodeDto(
    Guid Id,
    Guid? ParentMessageId,
    string Role,
    DateTime CreatedAtUtc);

public sealed record AgentCatalogResponseDto(
    bool Enabled,
    bool IsConfigured,
    string ProviderSource,
    Guid? DefaultProviderId,
    string? DefaultProviderName,
    string Provider,
    string Model,
    string? EndpointHost,
    string? UnconfiguredReason,
    bool RequireApprovalForWriteTools,
    bool ContextCompactionEnabled,
    int CompactionTokenBudget,
    bool AutoDiagnoseAlerts,
    bool OutputRedactionEnabled,
    long DailyUserTokenBudget,
    long DailyGlobalTokenBudget,
    int EnabledMcpServerCount,
    int EnabledSkillCount,
    IReadOnlyList<AgentProviderOptionDto> Providers,
    IReadOnlyList<AgentCatalogItemDto> Agents,
    IReadOnlyDictionary<string, AgentModuleCopilotPolicyDto>? ModulePolicies = null,
    IReadOnlyList<AgentQuickActionDto>? QuickActions = null,
    IReadOnlyList<AgentSkillSummaryDto>? AvailableSkills = null);

public sealed record AgentSessionSummaryDto(
    Guid Id,
    string AgentName,
    string Title,
    Guid? ProviderId,
    string ProviderSource,
    string? ProviderNameSnapshot,
    string? ProviderTypeSnapshot,
    string? EndpointHostSnapshot,
    string? ModelSnapshot,
    bool IsProviderAvailable,
    string? ProviderUnavailableCode,
    int MessageCount,
    bool HasPendingApproval,
    DateTime? LastMessageAtUtc,
    DateTime CreatedAtUtc,
    DateTime UpdatedAtUtc,
    string RowVersion,
    bool IsAgentAvailable = true,
    string? AgentUnavailableCode = null);

public sealed record AgentToolCallTraceDto(
    string? CallId,
    string Name,
    string Status,
    long? DurationMs,
    string? Summary,
    string? ArgumentsJson = null,
    string? ResultJson = null);

public sealed record AgentPendingApprovalDto(
    string RequestId,
    string ToolName,
    string ArgumentsJson,
    DateTime CreatedAtUtc);

public sealed record AgentAttachmentMetaDto(
    string FileName,
    string ContentType,
    long SizeBytes,
    string Kind,
    string Sha256Prefix,
    Guid? FileId = null);

public sealed record AgentMessageDto(
    Guid Id,
    string Role,
    string Content,
    IReadOnlyList<AgentToolCallTraceDto> ToolCalls,
    IReadOnlyList<AgentAttachmentMetaDto> Attachments,
    string? ProviderNameSnapshot,
    string? ModelSnapshot,
    string TraceId,
    long? InputTokens,
    long? OutputTokens,
    DateTime CreatedAtUtc,
    Guid? ParentMessageId = null,
    string Status = "completed",
    AgentMessageStatusDetailDto? StatusDetail = null,
    AgentMessageTimingDto? Timing = null,
    AgentMessageFeedbackDto? Feedback = null);

public sealed record AgentSessionMessagesPageDto(
    IReadOnlyList<AgentMessageDto> Messages,
    bool HasEarlierMessages,
    Guid? OldestLoadedMessageId);

public sealed record AgentSessionDetailDto(
    Guid Id,
    string AgentName,
    string Title,
    Guid? ProviderId,
    string ProviderSource,
    string? ProviderNameSnapshot,
    string? ProviderTypeSnapshot,
    string? EndpointHostSnapshot,
    string? ModelSnapshot,
    bool IsProviderAvailable,
    string? ProviderUnavailableCode,
    int? ContextWindowTokens,
    int EffectiveCompactionTokenBudget,
    long? LastContextTokens,
    int MessageCount,
    IReadOnlyList<AgentPendingApprovalDto> PendingApprovals,
    IReadOnlyList<AgentTodoItemDto> Todos,
    DateTime? LastMessageAtUtc,
    DateTime CreatedAtUtc,
    DateTime UpdatedAtUtc,
    string RowVersion,
    IReadOnlyList<AgentMessageDto> Messages,
    bool IsAgentAvailable = true,
    string? AgentUnavailableCode = null,
    string? AgentDisplayName = null,
    string AgentMode = "execute",
    Guid? ActiveLeafMessageId = null,
    bool HasEarlierMessages = false,
    Guid? OldestLoadedMessageId = null,
    IReadOnlyList<AgentBranchNodeDto>? BranchNodes = null,
    IReadOnlyList<AgentFollowUpSuggestionDto>? FollowUpSuggestions = null);

public sealed record CreateAgentSessionRequest(
    string? AgentName = null,
    [StringLength(200)] string? Title = null,
    Guid? ProviderId = null,
    [StringLength(128)] string? Model = null);

public sealed record RenameAgentSessionRequest(
    [Required, StringLength(200, MinimumLength = 1)] string Title,
    [Required] string RowVersion);

public sealed record SwitchAgentSessionModelRequest(
    Guid? ProviderId,
    [Required, StringLength(128, MinimumLength = 1)] string Model,
    [Required] string RowVersion);

public sealed record SwitchAgentSessionModeRequest(
    [Required, StringLength(16, MinimumLength = 1)] string Mode,
    [Required] string RowVersion);

public sealed record SendAgentMessageRequest(
    [Required, StringLength(8000, MinimumLength = 1)] string Message,
    string? RowVersion = null,
    [StringLength(16)] string? ReasoningEffort = null,
    AgentPageContextDto? PageContext = null,
    [StringLength(16)] string? AgentMode = null);

public sealed record InjectRunMessageRequest(
    [Required, StringLength(4000, MinimumLength = 1)] string Message);

public sealed record InjectRunMessageResponseDto(
    bool Injected,
    int PendingCount);

public sealed record ReloadAgentMessageRequest(
    string? RowVersion = null,
    Guid? ProviderId = null,
    [StringLength(128)] string? Model = null,
    [StringLength(16)] string? ReasoningEffort = null);

public sealed record EditAgentMessageRequest(
    [Required, StringLength(8000, MinimumLength = 1)] string Message,
    string? RowVersion = null,
    [StringLength(16)] string? ReasoningEffort = null);

public sealed record SwitchAgentBranchRequest(
    [Required] Guid TargetMessageId,
    string? RowVersion = null);

public sealed record SubmitAgentMessageFeedbackRequest(
    [Required, StringLength(16, MinimumLength = 1)] string Rating,
    [StringLength(64)] string? Category = null,
    [StringLength(1000)] string? Comment = null);

public sealed record AgentApprovalDecisionItem(
    [Required, StringLength(128, MinimumLength = 1)] string RequestId,
    bool Approved,
    [StringLength(500)] string? Reason = null);

public sealed record SubmitAgentApprovalRequest(
    [StringLength(128)] string? RequestId = null,
    bool Approved = false,
    [StringLength(500)] string? Reason = null,
    string? RowVersion = null,
    [StringLength(16)] string? ReasoningEffort = null,
    IReadOnlyList<AgentApprovalDecisionItem>? Decisions = null);

public sealed record AgentUsageProviderBreakdownDto(
    string ProviderName,
    string Model,
    int Runs,
    long InputTokens,
    long OutputTokens,
    int PositiveFeedbackCount = 0,
    int NegativeFeedbackCount = 0);

public sealed record AgentUsageDailyPointDto(
    string Date,
    int Runs,
    long InputTokens,
    long OutputTokens);

public sealed record AgentUsageSummaryDto(
    int Days,
    string Scope,
    int TotalSessions,
    int TotalChatRuns,
    int TotalDiagnosisRuns,
    long TotalInputTokens,
    long TotalOutputTokens,
    long TodayUserTokensUsed,
    long DailyUserTokenBudget,
    long TodayGlobalTokensUsed,
    long DailyGlobalTokenBudget,
    IReadOnlyList<AgentUsageProviderBreakdownDto> ByProviderModel,
    IReadOnlyList<AgentUsageDailyPointDto> DailySeries);

public sealed record AgentAlertDiagnosisDto(
    Guid Id,
    Guid AlertIncidentId,
    string TriggerSource,
    string? TriggeredByName,
    string Status,
    string? ProviderNameSnapshot,
    string? ModelSnapshot,
    string? Summary,
    string? ProbableRootCause,
    string? Confidence,
    string? ImpactAssessment,
    IReadOnlyList<string> EvidenceItems,
    IReadOnlyList<string> RecommendedActions,
    IReadOnlyList<string> RelatedTraceIds,
    string? ErrorCode,
    string? ErrorMessage,
    long? InputTokens,
    long? OutputTokens,
    long? DurationMs,
    string TraceId,
    DateTime CreatedAtUtc,
    DateTime? CompletedAtUtc);

public sealed record TriggerAlertDiagnosisResponseDto(
    Guid DiagnosisId,
    Guid AlertIncidentId,
    string Status,
    bool Deduplicated);

public sealed record AgentMcpDiscoveredToolDto(
    string RawName,
    string NamespacedName,
    string Description);

public sealed record AgentMcpServerDto(
    Guid Id,
    string Name,
    string Slug,
    string? Description,
    string TransportType,
    string Endpoint,
    string? EndpointHost,
    string AuthType,
    string? AuthHeaderName,
    bool HasAuthSecret,
    string? AuthSecretMask,
    IReadOnlyList<string> AllowedTools,
    IReadOnlyList<string> ReadOnlyTools,
    bool RequireApprovalForAllTools,
    string? RequiredPermission,
    int TimeoutSeconds,
    bool IsEnabled,
    int SortOrder,
    IReadOnlyList<AgentMcpDiscoveredToolDto> DiscoveredTools,
    DateTime? LastSyncedAtUtc,
    DateTime CreatedAtUtc,
    DateTime UpdatedAtUtc,
    string RowVersion);

public sealed record CreateAgentMcpServerRequest(
    [Required, StringLength(100, MinimumLength = 1)] string Name,
    [Required, StringLength(48, MinimumLength = 2)] string Slug,
    [StringLength(500)] string? Description,
    [Required, StringLength(32, MinimumLength = 1)] string TransportType,
    [Required, StringLength(500, MinimumLength = 1)] string Endpoint,
    [Required, StringLength(24, MinimumLength = 1)] string AuthType,
    [StringLength(64)] string? AuthHeaderName,
    [StringLength(512)] string? AuthSecret,
    IReadOnlyList<string>? AllowedTools = null,
    IReadOnlyList<string>? ReadOnlyTools = null,
    bool RequireApprovalForAllTools = true,
    [StringLength(100)] string? RequiredPermission = null,
    [Range(5, 120)] int TimeoutSeconds = 30,
    bool IsEnabled = true,
    int SortOrder = 0);

public sealed record UpdateAgentMcpServerRequest(
    [Required, StringLength(100, MinimumLength = 1)] string Name,
    [Required, StringLength(48, MinimumLength = 2)] string Slug,
    [StringLength(500)] string? Description,
    [Required, StringLength(32, MinimumLength = 1)] string TransportType,
    [Required, StringLength(500, MinimumLength = 1)] string Endpoint,
    [Required, StringLength(24, MinimumLength = 1)] string AuthType,
    [StringLength(64)] string? AuthHeaderName,
    [StringLength(512)] string? AuthSecret,
    bool ClearAuthSecret,
    IReadOnlyList<string>? AllowedTools,
    IReadOnlyList<string>? ReadOnlyTools,
    bool RequireApprovalForAllTools,
    [StringLength(100)] string? RequiredPermission,
    [Range(5, 120)] int TimeoutSeconds,
    bool IsEnabled,
    int SortOrder,
    [Required] string RowVersion);

public sealed record TestAgentMcpServerResponseDto(
    bool Succeeded,
    string? EndpointHost,
    long LatencyMs,
    int ToolCount,
    IReadOnlyList<AgentMcpDiscoveredToolDto> Tools,
    string Message,
    string? ErrorCode);

public sealed record AgentStreamEvent(
    string EventType,
    object Payload);

public sealed record AgentOpsDigestStageDto(
    string Stage,
    string ExecutorId,
    long DurationMs,
    string SummaryPreview);

public sealed record AgentOpsDigestSummaryDto(
    Guid Id,
    string TriggerSource,
    string? TriggeredByName,
    string Status,
    string Title,
    string? ProviderNameSnapshot,
    string? ModelSnapshot,
    long? InputTokens,
    long? OutputTokens,
    long? DurationMs,
    string? ErrorCode,
    DateTime CreatedAtUtc,
    DateTime? CompletedAtUtc);

public sealed record AgentOpsDigestDetailDto(
    Guid Id,
    string TriggerSource,
    string? TriggeredByName,
    string Status,
    string Title,
    string? ProviderNameSnapshot,
    string? ModelSnapshot,
    string? ReportMarkdown,
    IReadOnlyList<AgentOpsDigestStageDto> Stages,
    string? ErrorCode,
    string? ErrorMessage,
    long? InputTokens,
    long? OutputTokens,
    long? DurationMs,
    string TraceId,
    DateTime CreatedAtUtc,
    DateTime? CompletedAtUtc);

public sealed record TriggerOpsDigestResponseDto(
    Guid DigestId,
    string Status,
    bool Deduplicated);

public sealed record AgentSkillDto(
    Guid Id,
    string Name,
    string Slug,
    string Category,
    string Description,
    string ContentMarkdown,
    string? RequiredPermission,
    bool IsEnabled,
    int SortOrder,
    DateTime CreatedAtUtc,
    DateTime UpdatedAtUtc,
    string RowVersion);

public sealed record CreateAgentSkillRequest(
    [Required, StringLength(100, MinimumLength = 1)] string Name,
    [Required, StringLength(64, MinimumLength = 2)] string Slug,
    [Required, StringLength(48, MinimumLength = 1)] string Category,
    [Required, StringLength(500, MinimumLength = 1)] string Description,
    [Required, StringLength(40000, MinimumLength = 1)] string ContentMarkdown,
    [StringLength(100)] string? RequiredPermission = null,
    bool IsEnabled = true,
    int SortOrder = 0);

public sealed record UpdateAgentSkillRequest(
    [Required, StringLength(100, MinimumLength = 1)] string Name,
    [Required, StringLength(64, MinimumLength = 2)] string Slug,
    [Required, StringLength(48, MinimumLength = 1)] string Category,
    [Required, StringLength(500, MinimumLength = 1)] string Description,
    [Required, StringLength(40000, MinimumLength = 1)] string ContentMarkdown,
    [StringLength(100)] string? RequiredPermission,
    bool IsEnabled,
    int SortOrder,
    [Required] string RowVersion);

// ──────────────────────────────────────────────────────────────
// Agent Maintenance Platform (DB-backed Agent Definitions, Revisions, Import/Export)
// ──────────────────────────────────────────────────────────────

public sealed record AgentDefinitionSummaryDto(
    Guid Id,
    string Slug,
    string DisplayName,
    string Description,
    string Icon,
    string Category,
    string? OwnerModuleKey,
    bool IsBuiltIn,
    bool IsEnabled,
    int SortOrder,
    string? RequiredPermission,
    Guid? DefaultProviderId,
    string? DefaultProviderName,
    string? DefaultModel,
    string? DefaultReasoningEffort,
    string BuiltinToolMode,
    int AllowedBuiltinToolCount,
    string McpBindingMode,
    int AllowedMcpServerCount,
    string SkillBindingMode,
    int AllowedSkillCount,
    int SubAgentCount,
    int SessionCount,
    int CurrentVersion,
    DateTime CreatedAtUtc,
    DateTime UpdatedAtUtc,
    string RowVersion,
    string KnowledgeBindingMode = "None",
    int AllowedKnowledgeCollectionCount = 0,
    bool AllowLongTermMemory = true);

public sealed record AgentDefinitionDetailDto(
    Guid Id,
    string Slug,
    string DisplayName,
    string Description,
    string Icon,
    string Category,
    string? OwnerModuleKey,
    bool IsBuiltIn,
    bool IsEnabled,
    int SortOrder,
    string? RequiredPermission,
    string SystemInstructions,
    IReadOnlyList<string> SuggestedPrompts,
    Guid? DefaultProviderId,
    string? DefaultProviderName,
    string? DefaultModel,
    string? DefaultReasoningEffort,
    double? TemperatureOverride,
    int? MaxOutputTokensOverride,
    int? MaxToolRoundsOverride,
    string BuiltinToolMode,
    IReadOnlyList<string> AllowedBuiltinTools,
    string McpBindingMode,
    IReadOnlyList<Guid> AllowedMcpServerIds,
    string SkillBindingMode,
    IReadOnlyList<Guid> AllowedSkillIds,
    IReadOnlyList<string> SubAgentSlugs,
    bool AllowHistoricalKnowledgeRag,
    bool AllowTodoTracking,
    bool AllowContextCompaction,
    bool ForceApprovalForWriteTools,
    int CurrentVersion,
    DateTime CreatedAtUtc,
    DateTime UpdatedAtUtc,
    string RowVersion,
    string KnowledgeBindingMode = "None",
    IReadOnlyList<Guid>? AllowedKnowledgeCollectionIds = null,
    string KnowledgeSearchMode = "BeforeAIInvoke",
    bool AllowLongTermMemory = true);

public sealed record CreateAgentDefinitionRequest(
    [Required, StringLength(64, MinimumLength = 2)] string Slug,
    [Required, StringLength(100, MinimumLength = 1)] string DisplayName,
    [Required, StringLength(500, MinimumLength = 1)] string Description,
    [Required, StringLength(32000, MinimumLength = 1)] string SystemInstructions,
    [StringLength(48)] string Icon = "RobotOutlined",
    [StringLength(48)] string Category = "operations",
    [StringLength(100)] string? RequiredPermission = null,
    IReadOnlyList<string>? SuggestedPrompts = null,
    Guid? DefaultProviderId = null,
    [StringLength(128)] string? DefaultModel = null,
    [StringLength(16)] string? DefaultReasoningEffort = null,
    [Range(0.0, 2.0)] double? TemperatureOverride = null,
    [Range(128, 32768)] int? MaxOutputTokensOverride = null,
    [Range(1, 20)] int? MaxToolRoundsOverride = null,
    [StringLength(16)] string BuiltinToolMode = "Selected",
    IReadOnlyList<string>? AllowedBuiltinTools = null,
    [StringLength(16)] string McpBindingMode = "None",
    IReadOnlyList<Guid>? AllowedMcpServerIds = null,
    [StringLength(16)] string SkillBindingMode = "All",
    IReadOnlyList<Guid>? AllowedSkillIds = null,
    IReadOnlyList<string>? SubAgentSlugs = null,
    bool AllowHistoricalKnowledgeRag = false,
    bool AllowTodoTracking = true,
    bool AllowContextCompaction = true,
    bool ForceApprovalForWriteTools = false,
    bool IsEnabled = true,
    int SortOrder = 100,
    [StringLength(200)] string? ChangeSummary = null,
    [StringLength(16)] string KnowledgeBindingMode = "None",
    IReadOnlyList<Guid>? AllowedKnowledgeCollectionIds = null,
    [StringLength(32)] string KnowledgeSearchMode = "BeforeAIInvoke",
    bool AllowLongTermMemory = true);

public sealed record UpdateAgentDefinitionRequest(
    [Required, StringLength(100, MinimumLength = 1)] string DisplayName,
    [Required, StringLength(500, MinimumLength = 1)] string Description,
    [Required, StringLength(32000, MinimumLength = 1)] string SystemInstructions,
    [StringLength(48)] string Icon,
    [StringLength(48)] string Category,
    [StringLength(100)] string? RequiredPermission,
    IReadOnlyList<string>? SuggestedPrompts,
    Guid? DefaultProviderId,
    [StringLength(128)] string? DefaultModel,
    [StringLength(16)] string? DefaultReasoningEffort,
    [Range(0.0, 2.0)] double? TemperatureOverride,
    [Range(128, 32768)] int? MaxOutputTokensOverride,
    [Range(1, 20)] int? MaxToolRoundsOverride,
    [StringLength(16)] string BuiltinToolMode,
    IReadOnlyList<string>? AllowedBuiltinTools,
    [StringLength(16)] string McpBindingMode,
    IReadOnlyList<Guid>? AllowedMcpServerIds,
    [StringLength(16)] string SkillBindingMode,
    IReadOnlyList<Guid>? AllowedSkillIds,
    IReadOnlyList<string>? SubAgentSlugs,
    bool AllowHistoricalKnowledgeRag,
    bool AllowTodoTracking,
    bool AllowContextCompaction,
    bool ForceApprovalForWriteTools,
    bool IsEnabled,
    int SortOrder,
    [Required] string RowVersion,
    [StringLength(200)] string? ChangeSummary = null,
    [StringLength(16)] string KnowledgeBindingMode = "None",
    IReadOnlyList<Guid>? AllowedKnowledgeCollectionIds = null,
    [StringLength(32)] string KnowledgeSearchMode = "BeforeAIInvoke",
    bool AllowLongTermMemory = true);

public sealed record CloneAgentDefinitionRequest(
    [StringLength(64)] string? Slug = null,
    [StringLength(100)] string? DisplayName = null);

public sealed record ResetAgentDefinitionRequest(
    [Required] string RowVersion);

public sealed record RollbackAgentDefinitionRequest(
    [Required] string RowVersion,
    [StringLength(200)] string? ChangeSummary = null);

public sealed record AgentDefinitionRevisionDto(
    Guid Id,
    int Version,
    string ChangeSummary,
    Guid? OperatorUserId,
    string? OperatorName,
    DateTime CreatedAtUtc,
    AgentDefinitionSnapshotDto Snapshot);

public sealed record AgentDefinitionSnapshotDto(
    string Slug,
    string DisplayName,
    string Description,
    string Icon,
    string Category,
    string? RequiredPermission,
    string SystemInstructions,
    IReadOnlyList<string> SuggestedPrompts,
    Guid? DefaultProviderId,
    string? DefaultModel,
    string? DefaultReasoningEffort,
    double? TemperatureOverride,
    int? MaxOutputTokensOverride,
    int? MaxToolRoundsOverride,
    string BuiltinToolMode,
    IReadOnlyList<string> AllowedBuiltinTools,
    string McpBindingMode,
    IReadOnlyList<Guid> AllowedMcpServerIds,
    string SkillBindingMode,
    IReadOnlyList<Guid> AllowedSkillIds,
    IReadOnlyList<string> SubAgentSlugs,
    bool AllowHistoricalKnowledgeRag,
    bool AllowTodoTracking,
    bool AllowContextCompaction,
    bool ForceApprovalForWriteTools,
    bool IsEnabled,
    int SortOrder,
    string KnowledgeBindingMode = "None",
    IReadOnlyList<Guid>? AllowedKnowledgeCollectionIds = null,
    string KnowledgeSearchMode = "BeforeAIInvoke",
    bool AllowLongTermMemory = true);

public sealed record AgentToolCatalogEntryDto(
    string Name,
    string Description,
    string? RequiredPermission,
    bool IsWriteOperation,
    string Category,
    string OwnerModuleKey,
    bool IsModuleEnabled = true,
    bool IsBlockedByModulePolicy = false);

public sealed record AgentMcpOptionDto(
    Guid Id,
    string Name,
    string Slug,
    bool IsEnabled,
    int DiscoveredToolCount,
    string? RequiredPermission);

public sealed record AgentSkillOptionDto(
    Guid Id,
    string Name,
    string Slug,
    string Category,
    bool IsEnabled,
    string? RequiredPermission);

public sealed record AgentSubAgentOptionDto(
    Guid Id,
    string Slug,
    string DisplayName,
    string Description,
    string Icon,
    bool IsEnabled,
    bool IsBuiltIn);

public sealed record AgentPermissionOptionDto(
    string Code,
    string Name,
    string Module);

public sealed record AgentKnowledgeOptionDto(
    Guid Id,
    string Name,
    string Slug,
    bool IsEnabled,
    int DocumentCount,
    int ChunkCount,
    string? RequiredPermission);

public sealed record AgentToolingCatalogResponseDto(
    IReadOnlyList<AgentToolCatalogEntryDto> BuiltinTools,
    IReadOnlyList<AgentMcpOptionDto> McpServers,
    IReadOnlyList<AgentSkillOptionDto> Skills,
    IReadOnlyList<AgentProviderOptionDto> Providers,
    IReadOnlyList<AgentSubAgentOptionDto> SubAgentCandidates,
    IReadOnlyList<AgentPermissionOptionDto> Permissions,
    IReadOnlyList<AgentKnowledgeOptionDto>? KnowledgeCollections = null);

public sealed record AgentDefinitionExportDto(
    string SchemaVersion,
    DateTime ExportedAtUtc,
    string Slug,
    string DisplayName,
    string Description,
    string Icon,
    string Category,
    string? RequiredPermission,
    string SystemInstructions,
    IReadOnlyList<string> SuggestedPrompts,
    string? DefaultProviderName,
    string? DefaultModel,
    string? DefaultReasoningEffort,
    double? TemperatureOverride,
    int? MaxOutputTokensOverride,
    int? MaxToolRoundsOverride,
    string BuiltinToolMode,
    IReadOnlyList<string> AllowedBuiltinTools,
    string McpBindingMode,
    IReadOnlyList<string> AllowedMcpServerSlugs,
    string SkillBindingMode,
    IReadOnlyList<string> AllowedSkillSlugs,
    IReadOnlyList<string> SubAgentSlugs,
    bool AllowHistoricalKnowledgeRag,
    bool AllowTodoTracking,
    bool AllowContextCompaction,
    bool ForceApprovalForWriteTools,
    bool IsEnabled,
    int SortOrder,
    string KnowledgeBindingMode = "None",
    IReadOnlyList<string>? AllowedKnowledgeCollectionSlugs = null,
    string KnowledgeSearchMode = "BeforeAIInvoke",
    bool AllowLongTermMemory = true);

public sealed record ImportAgentDefinitionRequest(
    [Required] AgentDefinitionExportDto Definition,
    [StringLength(16)] string Mode = "create",
    [StringLength(64)] string? OverrideSlug = null,
    [StringLength(100)] string? OverrideDisplayName = null);

public sealed record ImportAgentDefinitionResponseDto(
    AgentDefinitionDetailDto Definition,
    bool Overwritten,
    IReadOnlyList<string> Warnings);

// ──────────────────────────────────────────────────────────────
// Detached Background Runs & Resumable Event Stream (Part A)
// ──────────────────────────────────────────────────────────────

public sealed record AgentBackgroundRunDto(
    Guid Id,
    string RunKind,
    Guid? SessionId,
    Guid? WorkflowRunId,
    Guid UserId,
    string UserDisplayName,
    string AgentName,
    string Status,
    int LastEventSeq,
    string? ErrorCode,
    string? ErrorMessage,
    string TraceId,
    DateTime CreatedAtUtc,
    DateTime? StartedAtUtc,
    DateTime? CompletedAtUtc,
    DateTime UpdatedAtUtc,
    string RowVersion);

public sealed record AgentRunEventDto(
    int Seq,
    string EventType,
    string PayloadJson,
    DateTime CreatedAtUtc);

// ──────────────────────────────────────────────────────────────
// Multi-Agent Visual Workflow Orchestration + Checkpoints (Part B)
// ──────────────────────────────────────────────────────────────

public sealed record AgentWorkflowNodeDto(
    [Required, StringLength(64, MinimumLength = 1)] string NodeId,
    [Required, StringLength(64, MinimumLength = 1)] string AgentSlug,
    [Required, StringLength(120, MinimumLength = 1)] string DisplayName,
    [StringLength(2000)] string? InstructionOverride = null,
    bool RequireApprovalBefore = false,
    [StringLength(300)] string? ApprovalPrompt = null,
    Guid? ProviderId = null,
    [StringLength(128)] string? Model = null,
    [StringLength(16)] string? ReasoningEffort = null);

public sealed record AgentWorkflowEdgeDto(
    [Required, StringLength(64, MinimumLength = 1)] string FromNodeId,
    [Required, StringLength(64, MinimumLength = 1)] string ToNodeId,
    [StringLength(120)] string? ConditionLabel = null);

public sealed record AgentWorkflowGraphDto(
    IReadOnlyList<AgentWorkflowNodeDto> Nodes,
    IReadOnlyList<AgentWorkflowEdgeDto> Edges,
    int MaxIterations = 6,
    bool RequirePlanSignoff = false,
    int MaxStalls = 3);

public sealed record AgentWorkflowSummaryDto(
    Guid Id,
    string Slug,
    string DisplayName,
    string Description,
    string Pattern,
    int NodeCount,
    bool HasApprovalGate,
    string? RequiredPermission,
    bool IsBuiltIn,
    bool IsEnabled,
    int SortOrder,
    int RunCount,
    DateTime CreatedAtUtc,
    DateTime UpdatedAtUtc,
    string RowVersion,
    bool PublishAsAgent = false);

public sealed record AgentWorkflowDetailDto(
    Guid Id,
    string Slug,
    string DisplayName,
    string Description,
    string Pattern,
    AgentWorkflowGraphDto Graph,
    string MermaidPreview,
    string? RequiredPermission,
    bool IsBuiltIn,
    bool IsEnabled,
    int SortOrder,
    DateTime CreatedAtUtc,
    DateTime UpdatedAtUtc,
    string RowVersion,
    bool PublishAsAgent = false);

public sealed record CreateAgentWorkflowRequest(
    [Required, StringLength(64, MinimumLength = 2)] string Slug,
    [Required, StringLength(120, MinimumLength = 1)] string DisplayName,
    [Required, StringLength(500, MinimumLength = 1)] string Description,
    [Required, StringLength(32)] string Pattern,
    [Required] AgentWorkflowGraphDto Graph,
    [StringLength(100)] string? RequiredPermission = null,
    bool IsEnabled = true,
    int SortOrder = 0,
    bool PublishAsAgent = false);

public sealed record UpdateAgentWorkflowRequest(
    [Required, StringLength(120, MinimumLength = 1)] string DisplayName,
    [Required, StringLength(500, MinimumLength = 1)] string Description,
    [Required, StringLength(32)] string Pattern,
    [Required] AgentWorkflowGraphDto Graph,
    [StringLength(100)] string? RequiredPermission,
    bool IsEnabled,
    int SortOrder,
    [Required] string RowVersion,
    bool PublishAsAgent = false);

public sealed record CloneAgentWorkflowRequest(
    [StringLength(64)] string? Slug = null,
    [StringLength(120)] string? DisplayName = null);

public sealed record StartAgentWorkflowRunRequest(
    [Required, StringLength(4000, MinimumLength = 1)] string Prompt,
    Guid? ProviderId = null,
    [StringLength(128)] string? Model = null);

public sealed record AgentWorkflowStageStateDto(
    string NodeId,
    string AgentSlug,
    string DisplayName,
    string Status,
    long? DurationMs,
    string? OutputPreview,
    string? FullOutput,
    DateTime? StartedAtUtc,
    DateTime? CompletedAtUtc);

public sealed record AgentWorkflowPendingApprovalDto(
    string RequestId,
    string Kind,
    string PortId,
    string TargetNodeId,
    string TargetDisplayName,
    string Prompt,
    string? ToolName,
    string? ArgumentsJson,
    string? PreviousSummary,
    string CheckpointId,
    DateTime CreatedAtUtc);

public sealed record AgentWorkflowCheckpointDto(
    Guid Id,
    string CheckpointId,
    string? ParentCheckpointId,
    int StepIndex,
    string? ExecutorId,
    DateTime CreatedAtUtc);

public sealed record AgentWorkflowRunSummaryDto(
    Guid Id,
    Guid WorkflowId,
    string WorkflowSlug,
    string WorkflowNameSnapshot,
    string PatternSnapshot,
    Guid UserId,
    string UserDisplayName,
    string Prompt,
    string Status,
    Guid? BackgroundRunId,
    string? ProviderNameSnapshot,
    string? ModelSnapshot,
    bool HasPendingApproval,
    string? LatestCheckpointId,
    long? TotalInputTokens,
    long? TotalOutputTokens,
    long? DurationMs,
    string? ErrorCode,
    DateTime CreatedAtUtc,
    DateTime? CompletedAtUtc,
    DateTime UpdatedAtUtc,
    string RowVersion);

public sealed record AgentMagenticProgressEntryDto(
    int Round,
    bool IsRequestSatisfied,
    bool IsInLoop,
    bool IsProgressBeingMade,
    string NextSpeaker,
    string InstructionOrQuestion,
    DateTime RecordedAtUtc);

public sealed record AgentWriterCriticReviewDto(
    int Iteration,
    bool Approved,
    int Score,
    string Feedback,
    DateTime RecordedAtUtc);

public sealed record AgentWorkflowLedgersDto(
    string? TaskLedgerMarkdown = null,
    int PlanRevisionCount = 0,
    IReadOnlyList<AgentMagenticProgressEntryDto>? ProgressEntries = null,
    IReadOnlyList<AgentWriterCriticReviewDto>? CriticReviews = null);

public sealed record AgentWorkflowRunDetailDto(
    Guid Id,
    Guid WorkflowId,
    string WorkflowSlug,
    string WorkflowNameSnapshot,
    string PatternSnapshot,
    Guid UserId,
    string UserDisplayName,
    string Prompt,
    string Status,
    Guid? BackgroundRunId,
    string? ProviderNameSnapshot,
    string? ModelSnapshot,
    string? MermaidGraph,
    AgentWorkflowGraphDto GraphSnapshot,
    IReadOnlyList<AgentWorkflowStageStateDto> Stages,
    AgentWorkflowPendingApprovalDto? PendingApproval,
    IReadOnlyList<AgentWorkflowCheckpointDto> Checkpoints,
    string? LatestCheckpointId,
    string? FinalOutputMarkdown,
    long? TotalInputTokens,
    long? TotalOutputTokens,
    long? DurationMs,
    string TraceId,
    string? ErrorCode,
    string? ErrorMessage,
    DateTime CreatedAtUtc,
    DateTime? CompletedAtUtc,
    DateTime UpdatedAtUtc,
    string RowVersion,
    AgentWorkflowLedgersDto? Ledgers = null);

public sealed record SubmitWorkflowApprovalRequest(
    [Required, StringLength(128, MinimumLength = 1)] string RequestId,
    bool Approved,
    [StringLength(500)] string? Reason = null,
    string? RowVersion = null);

public sealed record ResumeWorkflowCheckpointRequest(
    string? RowVersion = null);

// ──────────────────────────────────────────────────────────────
// Vector Knowledge Base RAG (Isolated AgentVectorDb + Hybrid RRF)
// ──────────────────────────────────────────────────────────────

public sealed record AgentVectorStoreStatusDto(
    bool IsConfigured,
    bool IsConnected,
    bool IsPhysicallyIsolated,
    string? Host,
    string? DatabaseName,
    bool HasPgVectorExtension,
    bool HasPgTrgmExtension,
    string VectorEngineMode,
    string? DbaEnablePgVectorSql,
    int CollectionCount,
    int DocumentCount,
    int ChunkCount,
    string? ErrorCode,
    string? ErrorMessage);

public sealed record AgentKnowledgeCollectionDto(
    Guid Id,
    string Slug,
    string Name,
    string Description,
    Guid? EmbeddingProviderId,
    string? EmbeddingProviderName,
    string EmbeddingModel,
    int VectorDimensions,
    int ChunkSize,
    int ChunkOverlap,
    string? RequiredPermission,
    int DocumentCount,
    int ChunkCount,
    bool IsEnabled,
    DateTime CreatedAtUtc,
    DateTime UpdatedAtUtc);

public sealed record CreateAgentKnowledgeCollectionRequest(
    [Required, StringLength(64, MinimumLength = 2)] string Slug,
    [Required, StringLength(120, MinimumLength = 1)] string Name,
    [Required, StringLength(500, MinimumLength = 1)] string Description,
    Guid? EmbeddingProviderId = null,
    [Required, StringLength(128, MinimumLength = 1)] string EmbeddingModel = "text-embedding-3-small",
    [Range(64, 4096)] int VectorDimensions = 1536,
    [Range(200, 4000)] int ChunkSize = 800,
    [Range(0, 1000)] int ChunkOverlap = 120,
    [StringLength(100)] string? RequiredPermission = null,
    bool IsEnabled = true);

public sealed record UpdateAgentKnowledgeCollectionRequest(
    [Required, StringLength(120, MinimumLength = 1)] string Name,
    [Required, StringLength(500, MinimumLength = 1)] string Description,
    Guid? EmbeddingProviderId,
    [Required, StringLength(128, MinimumLength = 1)] string EmbeddingModel,
    [Range(64, 4096)] int VectorDimensions,
    [Range(200, 4000)] int ChunkSize,
    [Range(0, 1000)] int ChunkOverlap,
    [StringLength(100)] string? RequiredPermission,
    bool IsEnabled);

public sealed record AgentKnowledgeDocumentDto(
    Guid Id,
    Guid CollectionId,
    string Title,
    string SourceType,
    string? SourceUri,
    string ContentHash,
    string Status,
    int ChunkCount,
    string? ErrorMessage,
    DateTime CreatedAtUtc,
    DateTime UpdatedAtUtc);

public sealed record AgentKnowledgeChunkDto(
    Guid Id,
    int ChunkIndex,
    string Content,
    int TokenCount,
    bool HasEmbedding,
    int EmbeddingDimensions);

public sealed record IngestAgentKnowledgeDocumentRequest(
    [Required, StringLength(240, MinimumLength = 1)] string Title,
    [Required, StringLength(200000, MinimumLength = 1)] string Content,
    [StringLength(32)] string SourceType = "Markdown",
    [StringLength(500)] string? SourceUri = null);

public sealed record SyncKnowledgeDiagnosesResponseDto(
    int TotalSucceededDiagnoses,
    int SyncedCount,
    int TotalChunksCreated);

public sealed record AgentKnowledgeSearchRequest(
    [Required, StringLength(1000, MinimumLength = 1)] string Query,
    IReadOnlyList<Guid>? CollectionIds = null,
    [Range(1, 20)] int TopK = 6);

public sealed record AgentKnowledgeSearchHitDto(
    Guid ChunkId,
    Guid CollectionId,
    string CollectionSlug,
    string CollectionName,
    Guid DocumentId,
    string DocumentTitle,
    string SourceType,
    string? SourceUri,
    int ChunkIndex,
    string Content,
    int TokenCount,
    double? VectorSimilarity,
    double? KeywordScore,
    double RrfScore);

// ──────────────────────────────────────────────────────────────
// Cross-Session Long-Term Memory Center (User & Shared Memories)
// ──────────────────────────────────────────────────────────────

public sealed record AgentMemoryDto(
    Guid Id,
    string Scope,
    Guid? OwnerUserId,
    string? ModuleKey,
    string? RequiredPermission,
    string Category,
    string Content,
    string Keywords,
    Guid? SourceSessionId,
    int Importance,
    bool IsPinned,
    DateTime? LastAccessedAtUtc,
    DateTime CreatedAtUtc,
    DateTime UpdatedAtUtc,
    string RowVersion);

public sealed record CreateAgentMemoryRequest(
    [Required, StringLength(16)] string Scope,
    [Required, StringLength(32)] string Category,
    [Required, StringLength(2000, MinimumLength = 1)] string Content,
    [StringLength(400)] string? Keywords = null,
    [StringLength(64)] string? ModuleKey = null,
    [StringLength(100)] string? RequiredPermission = null,
    [Range(1, 5)] int Importance = 3,
    bool IsPinned = false);

public sealed record UpdateAgentMemoryRequest(
    [Required, StringLength(32)] string Category,
    [Required, StringLength(2000, MinimumLength = 1)] string Content,
    [StringLength(400)] string? Keywords,
    [StringLength(64)] string? ModuleKey,
    [StringLength(100)] string? RequiredPermission,
    [Range(1, 5)] int Importance,
    bool IsPinned,
    [Required] string RowVersion);

// ──────────────────────────────────────────────────────────────
// Parameter-Level Dynamic Policy Guardrails
// ──────────────────────────────────────────────────────────────

public sealed record AgentGuardrailArgumentAssertionDto(
    [Required, StringLength(128, MinimumLength = 1)] string Path,
    [Required, StringLength(16, MinimumLength = 1)] string Operator,
    [StringLength(500)] string? Value = null);

public sealed record AgentGuardrailConditionDto(
    [StringLength(8)] string MatchMode = "all",
    [StringLength(500)] string? TextRegex = null,
    IReadOnlyList<string>? Keywords = null,
    IReadOnlyList<AgentGuardrailArgumentAssertionDto>? ArgumentAssertions = null);

public sealed record AgentGuardrailRuleDto(
    Guid Id,
    string Name,
    string Description,
    string Phase,
    string? TargetAgentSlug,
    string? ToolNamePattern,
    AgentGuardrailConditionDto Condition,
    string Verdict,
    string EnforcementMode,
    string? MessageTemplate,
    int Priority,
    bool IsBuiltIn,
    bool IsEnabled,
    DateTime CreatedAtUtc,
    DateTime UpdatedAtUtc,
    string RowVersion);

public sealed record CreateAgentGuardrailRuleRequest(
    [Required, StringLength(120, MinimumLength = 1)] string Name,
    [Required, StringLength(500, MinimumLength = 1)] string Description,
    [Required, StringLength(24)] string Phase,
    [StringLength(64)] string? TargetAgentSlug,
    [StringLength(128)] string? ToolNamePattern,
    [Required] AgentGuardrailConditionDto Condition,
    [Required, StringLength(24)] string Verdict,
    [StringLength(16)] string EnforcementMode = "Enforce",
    [StringLength(500)] string? MessageTemplate = null,
    [Range(1, 10000)] int Priority = 100,
    bool IsEnabled = true);

public sealed record UpdateAgentGuardrailRuleRequest(
    [Required, StringLength(120, MinimumLength = 1)] string Name,
    [Required, StringLength(500, MinimumLength = 1)] string Description,
    [Required, StringLength(24)] string Phase,
    [StringLength(64)] string? TargetAgentSlug,
    [StringLength(128)] string? ToolNamePattern,
    [Required] AgentGuardrailConditionDto Condition,
    [Required, StringLength(24)] string Verdict,
    [Required, StringLength(16)] string EnforcementMode,
    [StringLength(500)] string? MessageTemplate,
    [Range(1, 10000)] int Priority,
    bool IsEnabled,
    [Required] string RowVersion);

public sealed record EvaluateAgentGuardrailRequest(
    [Required, StringLength(24)] string Phase,
    [StringLength(64)] string? AgentSlug = null,
    [StringLength(128)] string? ToolName = null,
    string? ArgumentsJson = null,
    [StringLength(4000)] string? Text = null);

public sealed record EvaluateAgentGuardrailResponseDto(
    bool Matched,
    Guid? MatchedRuleId,
    string? MatchedRuleName,
    string? Verdict,
    string? EnforcementMode,
    bool WouldEnforce,
    string? Message,
    string? MatchedDetail);

public sealed record AgentGuardrailLogDto(
    Guid Id,
    Guid? RuleId,
    string RuleNameSnapshot,
    string Phase,
    string Verdict,
    string EnforcementMode,
    bool WasEnforced,
    Guid? UserId,
    string? UserDisplayName,
    Guid? SessionId,
    string AgentName,
    string? ToolName,
    string MatchedDetail,
    string TraceId,
    DateTime CreatedAtUtc);
