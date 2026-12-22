export type AgentProviderType =
  | 'OpenAI'
  | 'AzureOpenAI'
  | 'OpenAICompatible'
  | 'Anthropic'
  | 'GoogleGemini';
export type AgentMcpTransportType = 'StreamableHttp' | 'Sse';
export type AgentMcpAuthType = 'None' | 'Bearer' | 'ApiKeyHeader';

export interface AgentToolInfoDto {
  name: string;
  description: string;
  requiredPermission: string | null;
  requiresApproval: boolean;
  category: string;
  source: string;
}

export interface AgentTodoItemDto {
  id: number;
  title: string;
  description: string | null;
  isComplete: boolean;
}

export interface AgentCatalogItemDto {
  name: string;
  displayName: string;
  description: string;
  suggestedPrompts: string[];
  availableTools: AgentToolInfoDto[];
  icon?: string;
  category?: string;
  isBuiltIn?: boolean;
  defaultProviderId?: string | null;
  defaultModel?: string | null;
  defaultReasoningEffort?: string | null;
  subAgentSlugs?: string[] | null;
  isWorkflowAgent?: boolean;
  workflowPattern?: string | null;
}

export interface AgentProviderOptionDto {
  id: string;
  name: string;
  providerType: string;
  endpointHost: string | null;
  defaultModel: string;
  models: string[];
  isDefault: boolean;
  contextWindowTokens: number | null;
}

export interface AgentProviderDto {
  id: string;
  name: string;
  providerType: string;
  endpoint: string | null;
  endpointHost: string | null;
  hasApiKey: boolean;
  apiKeyMask: string | null;
  organizationId: string | null;
  models: string[];
  defaultModel: string;
  requestTimeoutSeconds: number | null;
  temperature: number | null;
  maxOutputTokens: number | null;
  contextWindowTokens: number | null;
  isEnabled: boolean;
  isDefault: boolean;
  sortOrder: number;
  createdAtUtc: string;
  updatedAtUtc: string;
  rowVersion: string;
}

export interface CreateAgentProviderInput {
  name: string;
  providerType: string;
  endpoint: string | null;
  apiKey: string | null;
  organizationId: string | null;
  models: string[];
  defaultModel: string;
  requestTimeoutSeconds?: number | null;
  temperature?: number | null;
  maxOutputTokens?: number | null;
  contextWindowTokens?: number | null;
  isEnabled: boolean;
  isDefault: boolean;
  sortOrder: number;
}

export interface UpdateAgentProviderInput {
  name: string;
  providerType: string;
  endpoint: string | null;
  apiKey: string | null;
  clearApiKey: boolean;
  organizationId: string | null;
  models: string[];
  defaultModel: string;
  requestTimeoutSeconds: number | null;
  temperature: number | null;
  maxOutputTokens: number | null;
  contextWindowTokens: number | null;
  isEnabled: boolean;
  isDefault: boolean;
  sortOrder: number;
  rowVersion: string;
}

export interface SetDefaultAgentProviderInput {
  rowVersion: string;
}

export interface TestAgentProviderInput {
  model?: string | null;
}

export interface TestAgentProviderResponseDto {
  succeeded: boolean;
  model: string;
  endpointHost: string | null;
  latencyMs: number;
  message: string;
  errorCode: string | null;
}

export interface DiscoverAgentProviderModelsInput {
  providerId?: string | null;
  providerType: string;
  endpoint?: string | null;
  apiKey?: string | null;
  organizationId?: string | null;
}

export interface DiscoverAgentProviderModelsResponseDto {
  succeeded: boolean;
  endpointHost: string | null;
  latencyMs: number;
  models: string[];
  message: string;
  errorCode: string | null;
}

export interface AgentPageContextDto {
  moduleKey?: string | null;
  routePath?: string | null;
  entityType?: string | null;
  entityId?: string | null;
  titleHint?: string | null;
}

export interface AgentModuleCopilotPolicyDto {
  moduleKey: string;
  isAiEnabled: boolean;
  enableCopilotEntry: boolean;
  defaultAgentSlug: string | null;
}

export interface AgentQuickActionDto {
  moduleKey: string;
  code: string;
  titleKey: string;
  targetRoutePattern: string;
  defaultAgentSlug: string;
  promptTemplate: string;
  autoSend: boolean;
}

export interface AgentSkillSummaryDto {
  slug: string;
  name: string;
  category: string;
  description: string;
}

export interface AgentFollowUpSuggestionDto {
  title: string;
  prompt: string;
}

export interface AgentMessageStatusDetailDto {
  ruleId?: string | null;
  ruleName?: string | null;
  phase?: string | null;
  message?: string | null;
}

export interface AgentMessageTimingDto {
  ttftMs?: number | null;
  totalDurationMs?: number | null;
  tokensPerSecond?: number | null;
}

export interface AgentMessageFeedbackDto {
  rating: 'positive' | 'negative' | string;
  category?: string | null;
  comment?: string | null;
  updatedAtUtc: string;
}

export interface AgentBranchNodeDto {
  id: string;
  parentMessageId?: string | null;
  role: string;
  createdAtUtc: string;
}

export interface AgentCatalogResponseDto {
  enabled: boolean;
  isConfigured: boolean;
  providerSource: string;
  defaultProviderId: string | null;
  defaultProviderName: string | null;
  provider: string;
  model: string;
  endpointHost: string | null;
  unconfiguredReason: string | null;
  requireApprovalForWriteTools: boolean;
  contextCompactionEnabled: boolean;
  compactionTokenBudget: number;
  autoDiagnoseAlerts: boolean;
  outputRedactionEnabled: boolean;
  dailyUserTokenBudget: number;
  dailyGlobalTokenBudget: number;
  enabledMcpServerCount: number;
  enabledSkillCount: number;
  providers: AgentProviderOptionDto[];
  agents: AgentCatalogItemDto[];
  modulePolicies?: Record<string, AgentModuleCopilotPolicyDto> | null;
  quickActions?: AgentQuickActionDto[] | null;
  availableSkills?: AgentSkillSummaryDto[] | null;
}

export interface AgentSessionSummaryDto {
  id: string;
  agentName: string;
  title: string;
  providerId: string | null;
  providerSource: string;
  providerNameSnapshot: string | null;
  providerTypeSnapshot: string | null;
  endpointHostSnapshot: string | null;
  modelSnapshot: string | null;
  isProviderAvailable: boolean;
  providerUnavailableCode: string | null;
  messageCount: number;
  hasPendingApproval: boolean;
  lastMessageAtUtc: string | null;
  createdAtUtc: string;
  updatedAtUtc: string;
  rowVersion: string;
  isAgentAvailable?: boolean;
  agentUnavailableCode?: string | null;
}

export interface AgentToolCallTraceDto {
  callId: string | null;
  name: string;
  status: string;
  durationMs: number | null;
  summary: string | null;
  argumentsJson?: string | null;
  resultJson?: string | null;
}

export interface AgentPendingApprovalDto {
  requestId: string;
  toolName: string;
  argumentsJson: string;
  createdAtUtc: string;
}

export interface AgentAttachmentMetaDto {
  fileName: string;
  contentType: string;
  sizeBytes: number;
  kind: string;
  sha256Prefix: string;
  fileId?: string | null;
}

export interface AgentMessageDto {
  id: string;
  role: string;
  content: string;
  toolCalls: AgentToolCallTraceDto[];
  attachments: AgentAttachmentMetaDto[];
  providerNameSnapshot?: string | null;
  modelSnapshot?: string | null;
  traceId: string;
  inputTokens: number | null;
  outputTokens: number | null;
  createdAtUtc: string;
  parentMessageId?: string | null;
  status?: string;
  statusDetail?: AgentMessageStatusDetailDto | null;
  timing?: AgentMessageTimingDto | null;
  feedback?: AgentMessageFeedbackDto | null;
}

export interface AgentSessionMessagesPageDto {
  messages: AgentMessageDto[];
  hasEarlierMessages: boolean;
  oldestLoadedMessageId: string | null;
}

export interface AgentSessionDetailDto {
  id: string;
  agentName: string;
  title: string;
  providerId: string | null;
  providerSource: string;
  providerNameSnapshot: string | null;
  providerTypeSnapshot: string | null;
  endpointHostSnapshot: string | null;
  modelSnapshot: string | null;
  isProviderAvailable: boolean;
  providerUnavailableCode: string | null;
  contextWindowTokens: number | null;
  effectiveCompactionTokenBudget: number;
  lastContextTokens?: number | null;
  messageCount: number;
  pendingApprovals: AgentPendingApprovalDto[];
  todos: AgentTodoItemDto[];
  lastMessageAtUtc: string | null;
  createdAtUtc: string;
  updatedAtUtc: string;
  rowVersion: string;
  messages: AgentMessageDto[];
  isAgentAvailable?: boolean;
  agentUnavailableCode?: string | null;
  agentDisplayName?: string | null;
  agentMode?: AgentOperatingMode;
  activeLeafMessageId?: string | null;
  hasEarlierMessages?: boolean;
  oldestLoadedMessageId?: string | null;
  branchNodes?: AgentBranchNodeDto[] | null;
  followUpSuggestions?: AgentFollowUpSuggestionDto[] | null;
}

export interface CreateAgentSessionInput {
  agentName?: string | null;
  title?: string | null;
  providerId?: string | null;
  model?: string | null;
}

export interface RenameAgentSessionInput {
  title: string;
  rowVersion: string;
}

export interface SwitchAgentSessionModelInput {
  providerId: string | null;
  model: string;
  rowVersion: string;
}

export type AgentOperatingMode = 'execute' | 'plan';

export interface SwitchAgentSessionModeInput {
  mode: AgentOperatingMode;
  rowVersion: string;
}

export type AgentReasoningEffort = 'auto' | 'none' | 'low' | 'medium' | 'high' | 'xhigh';

export interface SendAgentMessageInput {
  message: string;
  rowVersion?: string | null;
  reasoningEffort?: AgentReasoningEffort | null;
  pageContext?: AgentPageContextDto | null;
  agentMode?: AgentOperatingMode | null;
}

export interface AgentApprovalDecisionItem {
  requestId: string;
  approved: boolean;
  reason?: string | null;
}

export interface SubmitAgentApprovalInput {
  requestId?: string | null;
  approved: boolean;
  reason?: string | null;
  rowVersion?: string | null;
  reasoningEffort?: AgentReasoningEffort | null;
  decisions?: AgentApprovalDecisionItem[] | null;
}

export interface AgentRunStartedEvent {
  sessionId: string;
  agentName: string;
  providerId?: string | null;
  providerName?: string | null;
  providerType?: string;
  model: string;
  traceId: string;
  startedAtUtc: string;
}

export interface AgentTextDeltaEvent {
  delta: string;
  nodeId?: string;
  executorId?: string;
}

export interface AgentReasoningDeltaEvent {
  delta: string;
}

export interface AgentToolStartedEvent {
  callId: string;
  name: string;
  argumentsPreview: string | null;
  argumentsJson?: string | null;
}

export interface AgentToolCompletedEvent {
  callId: string;
  name: string;
  status: string;
  durationMs: number | null;
  summary: string | null;
  resultJson?: string | null;
}

export interface AgentSuggestionsUpdatedEvent {
  sessionId: string;
  suggestions: AgentFollowUpSuggestionDto[];
}

export interface AgentMessageInjectedEvent {
  runId: string;
  message: string;
  pendingCount: number;
  injectedAtUtc: string;
}

export interface InjectRunMessageResponseDto {
  injected: boolean;
  pendingCount: number;
}

export interface ReloadAgentMessageInput {
  rowVersion?: string | null;
  providerId?: string | null;
  model?: string | null;
  reasoningEffort?: AgentReasoningEffort | null;
}

export interface EditAgentMessageInput {
  message: string;
  rowVersion?: string | null;
  reasoningEffort?: AgentReasoningEffort | null;
}

export interface SubmitAgentMessageFeedbackInput {
  rating: 'positive' | 'negative';
  category?: string | null;
  comment?: string | null;
}

export interface AgentApprovalRequiredEvent {
  requestId: string;
  toolName: string;
  argumentsJson: string;
  createdAtUtc: string;
}

export interface AgentUsageProviderBreakdownDto {
  providerName: string;
  model: string;
  runs: number;
  inputTokens: number;
  outputTokens: number;
  positiveFeedbackCount?: number;
  negativeFeedbackCount?: number;
}

export interface AgentUsageDailyPointDto {
  date: string;
  runs: number;
  inputTokens: number;
  outputTokens: number;
}

export interface AgentUsageSummaryDto {
  days: number;
  scope: string;
  totalSessions: number;
  totalChatRuns: number;
  totalDiagnosisRuns: number;
  totalInputTokens: number;
  totalOutputTokens: number;
  todayUserTokensUsed: number;
  dailyUserTokenBudget: number;
  todayGlobalTokensUsed: number;
  dailyGlobalTokenBudget: number;
  byProviderModel: AgentUsageProviderBreakdownDto[];
  dailySeries: AgentUsageDailyPointDto[];
}

export interface AgentAlertDiagnosisDto {
  id: string;
  alertIncidentId: string;
  triggerSource: string;
  triggeredByName: string | null;
  status: string;
  providerNameSnapshot: string | null;
  modelSnapshot: string | null;
  summary: string | null;
  probableRootCause: string | null;
  confidence: string | null;
  impactAssessment: string | null;
  evidenceItems: string[];
  recommendedActions: string[];
  relatedTraceIds: string[];
  errorCode: string | null;
  errorMessage: string | null;
  inputTokens: number | null;
  outputTokens: number | null;
  durationMs: number | null;
  traceId: string;
  createdAtUtc: string;
  completedAtUtc: string | null;
}

export interface TriggerAlertDiagnosisResponseDto {
  diagnosisId: string;
  alertIncidentId: string;
  status: string;
  deduplicated: boolean;
}

export interface AgentMcpDiscoveredToolDto {
  rawName: string;
  namespacedName: string;
  description: string;
}

export interface AgentMcpServerDto {
  id: string;
  name: string;
  slug: string;
  description: string | null;
  transportType: string;
  endpoint: string;
  endpointHost: string | null;
  authType: string;
  authHeaderName: string | null;
  hasAuthSecret: boolean;
  authSecretMask: string | null;
  allowedTools: string[];
  readOnlyTools: string[];
  requireApprovalForAllTools: boolean;
  requiredPermission: string | null;
  timeoutSeconds: number;
  isEnabled: boolean;
  sortOrder: number;
  discoveredTools: AgentMcpDiscoveredToolDto[];
  lastSyncedAtUtc: string | null;
  createdAtUtc: string;
  updatedAtUtc: string;
  rowVersion: string;
}

export interface CreateAgentMcpServerInput {
  name: string;
  slug: string;
  description: string | null;
  transportType: string;
  endpoint: string;
  authType: string;
  authHeaderName: string | null;
  authSecret: string | null;
  allowedTools?: string[] | null;
  readOnlyTools?: string[] | null;
  requireApprovalForAllTools: boolean;
  requiredPermission?: string | null;
  timeoutSeconds: number;
  isEnabled: boolean;
  sortOrder: number;
}

export interface UpdateAgentMcpServerInput {
  name: string;
  slug: string;
  description: string | null;
  transportType: string;
  endpoint: string;
  authType: string;
  authHeaderName: string | null;
  authSecret: string | null;
  clearAuthSecret: boolean;
  allowedTools: string[] | null;
  readOnlyTools: string[] | null;
  requireApprovalForAllTools: boolean;
  requiredPermission: string | null;
  timeoutSeconds: number;
  isEnabled: boolean;
  sortOrder: number;
  rowVersion: string;
}

export interface TestAgentMcpServerResponseDto {
  succeeded: boolean;
  endpointHost: string | null;
  latencyMs: number;
  toolCount: number;
  tools: AgentMcpDiscoveredToolDto[];
  message: string;
  errorCode: string | null;
}

export interface AgentTodosUpdatedEvent {
  todos: AgentTodoItemDto[];
}

export interface AgentMcpWarningEvent {
  message: string;
}

export interface AgentRunCompletedEvent {
  sessionId: string;
  rowVersion: string;
  messageId: string | null;
  inputTokens: number | null;
  outputTokens: number | null;
  lastContextTokens?: number | null;
  timing?: AgentMessageTimingDto | null;
  pendingApprovals: AgentPendingApprovalDto[];
  todos?: AgentTodoItemDto[];
  completedAtUtc: string;
}

export interface AgentStreamErrorEvent {
  code: string;
  message: string;
  traceId?: string;
}

export interface AgentGuardrailBlockedEvent {
  ruleId?: string | null;
  ruleName: string;
  phase: string;
  message?: string | null;
}

export interface AgentStreamCallbacks {
  onRunStarted?: (event: AgentRunStartedEvent) => void;
  onReasoningDelta?: (event: AgentReasoningDeltaEvent) => void;
  onTextDelta?: (event: AgentTextDeltaEvent) => void;
  onToolStarted?: (event: AgentToolStartedEvent) => void;
  onToolCompleted?: (event: AgentToolCompletedEvent) => void;
  onTodosUpdated?: (event: AgentTodosUpdatedEvent) => void;
  onMcpWarning?: (event: AgentMcpWarningEvent) => void;
  onGuardrailBlocked?: (event: AgentGuardrailBlockedEvent) => void;
  onApprovalRequired?: (event: AgentApprovalRequiredEvent) => void;
  onRunCompleted?: (event: AgentRunCompletedEvent) => void;
  onRunCancelled?: (event: { runId?: string; message?: string; messageId?: string | null }) => void;
  onSuggestionsUpdated?: (event: AgentSuggestionsUpdatedEvent) => void;
  onMessageInjected?: (event: AgentMessageInjectedEvent) => void;
  onError?: (event: AgentStreamErrorEvent) => void;
  onReconnecting?: (attempt: number) => void;
  // Workflow-specific live events (when streaming a WorkflowRun)
  onWorkflowStarted?: (event: AgentWorkflowStartedEvent) => void;
  onWorkflowStageStarted?: (event: AgentWorkflowStageStartedEvent) => void;
  onWorkflowStageCompleted?: (event: AgentWorkflowStageCompletedEvent) => void;
  onWorkflowLedgerUpdated?: (event: AgentWorkflowLedgerUpdatedEvent) => void;
  onCheckpointSaved?: (event: AgentWorkflowCheckpointSavedEvent) => void;
  onWorkflowApprovalRequired?: (event: AgentWorkflowPendingApprovalDto) => void;
  onWorkflowApprovalResolved?: (event: AgentWorkflowApprovalResolvedEvent) => void;
  onWorkflowWarning?: (event: { workflowRunId?: string; message: string }) => void;
  onWorkflowCompleted?: (event: AgentWorkflowCompletedEvent) => void;
}

export interface AgentOpsDigestStageDto {
  stage: string;
  executorId: string;
  durationMs: number;
  summaryPreview: string;
}

export interface AgentOpsDigestSummaryDto {
  id: string;
  triggerSource: string;
  triggeredByName: string | null;
  status: string;
  title: string;
  providerNameSnapshot: string | null;
  modelSnapshot: string | null;
  inputTokens: number | null;
  outputTokens: number | null;
  durationMs: number | null;
  errorCode: string | null;
  createdAtUtc: string;
  completedAtUtc: string | null;
}

export interface AgentOpsDigestDetailDto {
  id: string;
  triggerSource: string;
  triggeredByName: string | null;
  status: string;
  title: string;
  providerNameSnapshot: string | null;
  modelSnapshot: string | null;
  reportMarkdown: string | null;
  stages: AgentOpsDigestStageDto[];
  errorCode: string | null;
  errorMessage: string | null;
  inputTokens: number | null;
  outputTokens: number | null;
  durationMs: number | null;
  traceId: string;
  createdAtUtc: string;
  completedAtUtc: string | null;
}

export interface TriggerOpsDigestResponseDto {
  digestId: string;
  status: string;
  deduplicated: boolean;
}

export interface AgentSkillDto {
  id: string;
  name: string;
  slug: string;
  category: string;
  description: string;
  contentMarkdown: string;
  requiredPermission: string | null;
  isEnabled: boolean;
  sortOrder: number;
  createdAtUtc: string;
  updatedAtUtc: string;
  rowVersion: string;
}

export interface CreateAgentSkillInput {
  name: string;
  slug: string;
  category: string;
  description: string;
  contentMarkdown: string;
  requiredPermission?: string | null;
  isEnabled: boolean;
  sortOrder: number;
}

export interface UpdateAgentSkillInput {
  name: string;
  slug: string;
  category: string;
  description: string;
  contentMarkdown: string;
  requiredPermission: string | null;
  isEnabled: boolean;
  sortOrder: number;
  rowVersion: string;
}

// ──────────────────────────────────────────────────────────────
// Agent Maintenance Platform (Definitions, Revisions, Import/Export)
// ──────────────────────────────────────────────────────────────

export type AgentBuiltinToolMode = 'Selected' | 'All';
export type AgentResourceBindingMode = 'None' | 'Selected' | 'All';
export type AgentKnowledgeSearchMode = 'BeforeAIInvoke' | 'OnDemandFunctionCalling';

export interface AgentDefinitionSummaryDto {
  id: string;
  slug: string;
  displayName: string;
  description: string;
  icon: string;
  category: string;
  ownerModuleKey: string | null;
  isBuiltIn: boolean;
  isEnabled: boolean;
  sortOrder: number;
  requiredPermission: string | null;
  defaultProviderId: string | null;
  defaultProviderName: string | null;
  defaultModel: string | null;
  defaultReasoningEffort: string | null;
  builtinToolMode: AgentBuiltinToolMode | string;
  allowedBuiltinToolCount: number;
  mcpBindingMode: AgentResourceBindingMode | string;
  allowedMcpServerCount: number;
  skillBindingMode: AgentResourceBindingMode | string;
  allowedSkillCount: number;
  subAgentCount: number;
  sessionCount: number;
  currentVersion: number;
  createdAtUtc: string;
  updatedAtUtc: string;
  rowVersion: string;
  knowledgeBindingMode?: AgentResourceBindingMode | string;
  allowedKnowledgeCollectionCount?: number;
  allowLongTermMemory?: boolean;
}

export interface AgentDefinitionDetailDto {
  id: string;
  slug: string;
  displayName: string;
  description: string;
  icon: string;
  category: string;
  ownerModuleKey: string | null;
  isBuiltIn: boolean;
  isEnabled: boolean;
  sortOrder: number;
  requiredPermission: string | null;
  systemInstructions: string;
  suggestedPrompts: string[];
  defaultProviderId: string | null;
  defaultProviderName: string | null;
  defaultModel: string | null;
  defaultReasoningEffort: string | null;
  temperatureOverride: number | null;
  maxOutputTokensOverride: number | null;
  maxToolRoundsOverride: number | null;
  builtinToolMode: AgentBuiltinToolMode | string;
  allowedBuiltinTools: string[];
  mcpBindingMode: AgentResourceBindingMode | string;
  allowedMcpServerIds: string[];
  skillBindingMode: AgentResourceBindingMode | string;
  allowedSkillIds: string[];
  subAgentSlugs: string[];
  allowHistoricalKnowledgeRag: boolean;
  allowTodoTracking: boolean;
  allowContextCompaction: boolean;
  forceApprovalForWriteTools: boolean;
  currentVersion: number;
  createdAtUtc: string;
  updatedAtUtc: string;
  rowVersion: string;
  knowledgeBindingMode?: AgentResourceBindingMode | string;
  allowedKnowledgeCollectionIds?: string[] | null;
  knowledgeSearchMode?: AgentKnowledgeSearchMode | string;
  allowLongTermMemory?: boolean;
}

export interface CreateAgentDefinitionInput {
  slug: string;
  displayName: string;
  description: string;
  systemInstructions: string;
  icon: string;
  category: string;
  requiredPermission?: string | null;
  suggestedPrompts: string[];
  defaultProviderId?: string | null;
  defaultModel?: string | null;
  defaultReasoningEffort?: string | null;
  temperatureOverride?: number | null;
  maxOutputTokensOverride?: number | null;
  maxToolRoundsOverride?: number | null;
  builtinToolMode: AgentBuiltinToolMode;
  allowedBuiltinTools: string[];
  mcpBindingMode: AgentResourceBindingMode;
  allowedMcpServerIds: string[];
  skillBindingMode: AgentResourceBindingMode;
  allowedSkillIds: string[];
  subAgentSlugs: string[];
  allowHistoricalKnowledgeRag: boolean;
  allowTodoTracking: boolean;
  allowContextCompaction: boolean;
  forceApprovalForWriteTools: boolean;
  isEnabled: boolean;
  sortOrder: number;
  changeSummary?: string | null;
  knowledgeBindingMode?: AgentResourceBindingMode;
  allowedKnowledgeCollectionIds?: string[] | null;
  knowledgeSearchMode?: AgentKnowledgeSearchMode;
  allowLongTermMemory?: boolean;
}

export interface UpdateAgentDefinitionInput {
  displayName: string;
  description: string;
  systemInstructions: string;
  icon: string;
  category: string;
  requiredPermission: string | null;
  suggestedPrompts: string[];
  defaultProviderId: string | null;
  defaultModel: string | null;
  defaultReasoningEffort: string | null;
  temperatureOverride: number | null;
  maxOutputTokensOverride: number | null;
  maxToolRoundsOverride: number | null;
  builtinToolMode: AgentBuiltinToolMode;
  allowedBuiltinTools: string[];
  mcpBindingMode: AgentResourceBindingMode;
  allowedMcpServerIds: string[];
  skillBindingMode: AgentResourceBindingMode;
  allowedSkillIds: string[];
  subAgentSlugs: string[];
  allowHistoricalKnowledgeRag: boolean;
  allowTodoTracking: boolean;
  allowContextCompaction: boolean;
  forceApprovalForWriteTools: boolean;
  isEnabled: boolean;
  sortOrder: number;
  rowVersion: string;
  changeSummary?: string | null;
  knowledgeBindingMode?: AgentResourceBindingMode;
  allowedKnowledgeCollectionIds?: string[] | null;
  knowledgeSearchMode?: AgentKnowledgeSearchMode;
  allowLongTermMemory?: boolean;
}

export interface CloneAgentDefinitionInput {
  slug?: string | null;
  displayName?: string | null;
}

export interface ResetAgentDefinitionInput {
  rowVersion: string;
}

export interface RollbackAgentDefinitionInput {
  rowVersion: string;
  changeSummary?: string | null;
}

export interface AgentDefinitionSnapshotDto {
  slug: string;
  displayName: string;
  description: string;
  icon: string;
  category: string;
  requiredPermission: string | null;
  systemInstructions: string;
  suggestedPrompts: string[];
  defaultProviderId: string | null;
  defaultModel: string | null;
  defaultReasoningEffort: string | null;
  temperatureOverride: number | null;
  maxOutputTokensOverride: number | null;
  maxToolRoundsOverride: number | null;
  builtinToolMode: string;
  allowedBuiltinTools: string[];
  mcpBindingMode: string;
  allowedMcpServerIds: string[];
  skillBindingMode: string;
  allowedSkillIds: string[];
  subAgentSlugs: string[];
  allowHistoricalKnowledgeRag: boolean;
  allowTodoTracking: boolean;
  allowContextCompaction: boolean;
  forceApprovalForWriteTools: boolean;
  isEnabled: boolean;
  sortOrder: number;
  knowledgeBindingMode?: string;
  allowedKnowledgeCollectionIds?: string[] | null;
  knowledgeSearchMode?: string;
  allowLongTermMemory?: boolean;
}

export interface AgentDefinitionRevisionDto {
  id: string;
  version: number;
  changeSummary: string;
  operatorUserId: string | null;
  operatorName: string | null;
  createdAtUtc: string;
  snapshot: AgentDefinitionSnapshotDto;
}

export interface AgentToolCatalogEntryDto {
  name: string;
  description: string;
  requiredPermission: string | null;
  isWriteOperation: boolean;
  category: string;
  ownerModuleKey: string;
  isModuleEnabled?: boolean;
  isBlockedByModulePolicy?: boolean;
}

export interface AgentMcpOptionDto {
  id: string;
  name: string;
  slug: string;
  isEnabled: boolean;
  discoveredToolCount: number;
  requiredPermission: string | null;
}

export interface AgentSkillOptionDto {
  id: string;
  name: string;
  slug: string;
  category: string;
  isEnabled: boolean;
  requiredPermission: string | null;
}

export interface AgentSubAgentOptionDto {
  id: string;
  slug: string;
  displayName: string;
  description: string;
  icon: string;
  isEnabled: boolean;
  isBuiltIn: boolean;
}

export interface AgentPermissionOptionDto {
  code: string;
  name: string;
  module: string;
}

export interface AgentKnowledgeOptionDto {
  id: string;
  name: string;
  slug: string;
  isEnabled: boolean;
  documentCount: number;
  chunkCount: number;
  requiredPermission: string | null;
}

export interface AgentToolingCatalogResponseDto {
  builtinTools: AgentToolCatalogEntryDto[];
  mcpServers: AgentMcpOptionDto[];
  skills: AgentSkillOptionDto[];
  providers: AgentProviderOptionDto[];
  subAgentCandidates: AgentSubAgentOptionDto[];
  permissions: AgentPermissionOptionDto[];
  knowledgeCollections?: AgentKnowledgeOptionDto[] | null;
}

export interface AgentDefinitionExportDto {
  schemaVersion: string;
  exportedAtUtc: string;
  slug: string;
  displayName: string;
  description: string;
  icon: string;
  category: string;
  requiredPermission: string | null;
  systemInstructions: string;
  suggestedPrompts: string[];
  defaultProviderName: string | null;
  defaultModel: string | null;
  defaultReasoningEffort: string | null;
  temperatureOverride: number | null;
  maxOutputTokensOverride: number | null;
  maxToolRoundsOverride: number | null;
  builtinToolMode: string;
  allowedBuiltinTools: string[];
  mcpBindingMode: string;
  allowedMcpServerSlugs: string[];
  skillBindingMode: string;
  allowedSkillSlugs: string[];
  subAgentSlugs: string[];
  allowHistoricalKnowledgeRag: boolean;
  allowTodoTracking: boolean;
  allowContextCompaction: boolean;
  forceApprovalForWriteTools: boolean;
  isEnabled: boolean;
  sortOrder: number;
  knowledgeBindingMode?: string;
  allowedKnowledgeCollectionSlugs?: string[] | null;
  knowledgeSearchMode?: string;
  allowLongTermMemory?: boolean;
}

export interface ImportAgentDefinitionInput {
  definition: AgentDefinitionExportDto;
  mode?: 'create' | 'overwrite';
  overrideSlug?: string | null;
  overrideDisplayName?: string | null;
}

export interface ImportAgentDefinitionResponseDto {
  definition: AgentDefinitionDetailDto;
  overwritten: boolean;
  warnings: string[];
}

// ── Detached Background Runs & Resumable Event Stream ──

export type AgentBackgroundRunStatus =
  | 'Queued'
  | 'Running'
  | 'WaitingApproval'
  | 'Completed'
  | 'Failed'
  | 'Cancelled';

export interface AgentBackgroundRunDto {
  id: string;
  runKind: string;
  sessionId: string | null;
  workflowRunId: string | null;
  userId: string;
  userDisplayName: string;
  agentName: string;
  status: AgentBackgroundRunStatus | string;
  lastEventSeq: number;
  errorCode: string | null;
  errorMessage: string | null;
  traceId: string;
  createdAtUtc: string;
  startedAtUtc: string | null;
  completedAtUtc: string | null;
  updatedAtUtc: string;
  rowVersion: string;
}

// ── Multi-Agent Visual Workflows & Checkpoints ──

export type AgentWorkflowPattern =
  | 'Sequential'
  | 'Concurrent'
  | 'Handoff'
  | 'GroupChat'
  | 'Magentic'
  | 'WriterCritic';

export interface AgentWorkflowNodeDto {
  nodeId: string;
  agentSlug: string;
  displayName: string;
  instructionOverride?: string | null;
  requireApprovalBefore?: boolean;
  approvalPrompt?: string | null;
  providerId?: string | null;
  model?: string | null;
  reasoningEffort?: string | null;
}

export interface AgentWorkflowEdgeDto {
  fromNodeId: string;
  toNodeId: string;
  conditionLabel?: string | null;
}

export interface AgentWorkflowGraphDto {
  nodes: AgentWorkflowNodeDto[];
  edges: AgentWorkflowEdgeDto[];
  maxIterations?: number;
  requirePlanSignoff?: boolean;
  maxStalls?: number;
}

export interface AgentWorkflowSummaryDto {
  id: string;
  slug: string;
  displayName: string;
  description: string;
  pattern: AgentWorkflowPattern | string;
  nodeCount: number;
  hasApprovalGate: boolean;
  requiredPermission: string | null;
  isBuiltIn: boolean;
  isEnabled: boolean;
  sortOrder: number;
  runCount: number;
  createdAtUtc: string;
  updatedAtUtc: string;
  rowVersion: string;
  publishAsAgent?: boolean;
}

export interface AgentWorkflowDetailDto {
  id: string;
  slug: string;
  displayName: string;
  description: string;
  pattern: AgentWorkflowPattern | string;
  graph: AgentWorkflowGraphDto;
  mermaidPreview: string;
  requiredPermission: string | null;
  isBuiltIn: boolean;
  isEnabled: boolean;
  sortOrder: number;
  createdAtUtc: string;
  updatedAtUtc: string;
  rowVersion: string;
  publishAsAgent?: boolean;
}

export interface CreateAgentWorkflowInput {
  slug: string;
  displayName: string;
  description: string;
  pattern: AgentWorkflowPattern | string;
  graph: AgentWorkflowGraphDto;
  requiredPermission?: string | null;
  isEnabled: boolean;
  sortOrder: number;
  publishAsAgent?: boolean;
}

export interface UpdateAgentWorkflowInput {
  displayName: string;
  description: string;
  pattern: AgentWorkflowPattern | string;
  graph: AgentWorkflowGraphDto;
  requiredPermission: string | null;
  isEnabled: boolean;
  sortOrder: number;
  rowVersion: string;
  publishAsAgent?: boolean;
}

export interface CloneAgentWorkflowInput {
  slug?: string | null;
  displayName?: string | null;
}

export interface StartAgentWorkflowRunInput {
  prompt: string;
  providerId?: string | null;
  model?: string | null;
}

export interface AgentWorkflowStageStateDto {
  nodeId: string;
  agentSlug: string;
  displayName: string;
  status: string;
  durationMs: number | null;
  outputPreview: string | null;
  fullOutput: string | null;
  startedAtUtc: string | null;
  completedAtUtc: string | null;
}

export interface AgentWorkflowPendingApprovalDto {
  requestId: string;
  kind: string;
  portId: string;
  targetNodeId: string;
  targetDisplayName: string;
  prompt: string;
  toolName: string | null;
  argumentsJson: string | null;
  previousSummary: string | null;
  checkpointId: string;
  createdAtUtc: string;
}

export interface AgentWorkflowCheckpointDto {
  id: string;
  checkpointId: string;
  parentCheckpointId: string | null;
  stepIndex: number;
  executorId: string | null;
  createdAtUtc: string;
}

export interface AgentWorkflowRunSummaryDto {
  id: string;
  workflowId: string;
  workflowSlug: string;
  workflowNameSnapshot: string;
  patternSnapshot: string;
  userId: string;
  userDisplayName: string;
  prompt: string;
  status: string;
  backgroundRunId: string | null;
  providerNameSnapshot: string | null;
  modelSnapshot: string | null;
  hasPendingApproval: boolean;
  latestCheckpointId: string | null;
  totalInputTokens: number | null;
  totalOutputTokens: number | null;
  durationMs: number | null;
  errorCode: string | null;
  createdAtUtc: string;
  completedAtUtc: string | null;
  updatedAtUtc: string;
  rowVersion: string;
}

export interface AgentMagenticProgressEntryDto {
  round: number;
  isRequestSatisfied: boolean;
  isInLoop: boolean;
  isProgressBeingMade: boolean;
  nextSpeaker: string;
  instructionOrQuestion: string;
  recordedAtUtc: string;
}

export interface AgentWriterCriticReviewDto {
  iteration: number;
  approved: boolean;
  score: number;
  feedback: string;
  recordedAtUtc: string;
}

export interface AgentWorkflowLedgersDto {
  taskLedgerMarkdown?: string | null;
  planRevisionCount: number;
  progressEntries?: AgentMagenticProgressEntryDto[] | null;
  criticReviews?: AgentWriterCriticReviewDto[] | null;
}

export interface AgentWorkflowRunDetailDto {
  id: string;
  workflowId: string;
  workflowSlug: string;
  workflowNameSnapshot: string;
  patternSnapshot: string;
  userId: string;
  userDisplayName: string;
  prompt: string;
  status: string;
  backgroundRunId: string | null;
  providerNameSnapshot: string | null;
  modelSnapshot: string | null;
  mermaidGraph: string | null;
  graphSnapshot: AgentWorkflowGraphDto;
  stages: AgentWorkflowStageStateDto[];
  pendingApproval: AgentWorkflowPendingApprovalDto | null;
  checkpoints: AgentWorkflowCheckpointDto[];
  latestCheckpointId: string | null;
  finalOutputMarkdown: string | null;
  totalInputTokens: number | null;
  totalOutputTokens: number | null;
  durationMs: number | null;
  traceId: string;
  errorCode: string | null;
  errorMessage: string | null;
  createdAtUtc: string;
  completedAtUtc: string | null;
  updatedAtUtc: string;
  rowVersion: string;
  ledgers?: AgentWorkflowLedgersDto | null;
}

export interface SubmitWorkflowApprovalInput {
  requestId: string;
  approved: boolean;
  reason?: string | null;
  rowVersion?: string | null;
}

export interface ResumeWorkflowCheckpointInput {
  rowVersion?: string | null;
}

export interface AgentWorkflowStartedEvent {
  workflowRunId: string;
  workflowSlug: string;
  pattern: string;
  resumedFromCheckpointId?: string | null;
  mermaidGraph?: string | null;
}

export interface AgentWorkflowStageStartedEvent {
  workflowRunId: string;
  nodeId: string;
  displayName: string;
  executorId: string;
}

export interface AgentWorkflowStageCompletedEvent {
  workflowRunId: string;
  nodeId: string;
  displayName: string;
  durationMs: number;
  outputPreview?: string | null;
}

export interface AgentWorkflowCheckpointSavedEvent {
  workflowRunId: string;
  checkpointId: string;
  parentCheckpointId: string | null;
  stepIndex: number;
  executorId: string | null;
  createdAtUtc: string;
}

export interface AgentWorkflowApprovalResolvedEvent {
  workflowRunId: string;
  requestId: string;
  approved: boolean;
  reason?: string | null;
}

export interface AgentWorkflowCompletedEvent {
  workflowRunId: string;
  finalOutputMarkdown: string;
  latestCheckpointId?: string | null;
  totalInputTokens?: number | null;
  totalOutputTokens?: number | null;
  durationMs?: number | null;
}

export interface AgentWorkflowLedgerUpdatedEvent {
  workflowRunId: string;
  kind: 'magentic_plan_created' | 'magentic_replanned' | 'magentic_progress' | 'writer_critic_review' | string;
  taskLedgerMarkdown?: string | null;
  planRevisionCount?: number;
  progressEntry?: AgentMagenticProgressEntryDto;
  criticReview?: AgentWriterCriticReviewDto;
}

// ── Isolated Vector Knowledge Base RAG ──

export interface AgentVectorStoreStatusDto {
  isConfigured: boolean;
  isConnected: boolean;
  isPhysicallyIsolated: boolean;
  host: string | null;
  databaseName: string | null;
  hasPgVectorExtension: boolean;
  hasPgTrgmExtension: boolean;
  vectorEngineMode: string;
  dbaEnablePgVectorSql: string | null;
  collectionCount: number;
  documentCount: number;
  chunkCount: number;
  errorCode: string | null;
  errorMessage: string | null;
}

export interface AgentKnowledgeCollectionDto {
  id: string;
  slug: string;
  name: string;
  description: string;
  embeddingProviderId: string | null;
  embeddingProviderName: string | null;
  embeddingModel: string;
  vectorDimensions: number;
  chunkSize: number;
  chunkOverlap: number;
  requiredPermission: string | null;
  documentCount: number;
  chunkCount: number;
  isEnabled: boolean;
  createdAtUtc: string;
  updatedAtUtc: string;
}

export interface CreateAgentKnowledgeCollectionInput {
  slug: string;
  name: string;
  description: string;
  embeddingProviderId?: string | null;
  embeddingModel: string;
  vectorDimensions: number;
  chunkSize: number;
  chunkOverlap: number;
  requiredPermission?: string | null;
  isEnabled: boolean;
}

export interface UpdateAgentKnowledgeCollectionInput {
  name: string;
  description: string;
  embeddingProviderId: string | null;
  embeddingModel: string;
  vectorDimensions: number;
  chunkSize: number;
  chunkOverlap: number;
  requiredPermission: string | null;
  isEnabled: boolean;
}

export interface AgentKnowledgeDocumentDto {
  id: string;
  collectionId: string;
  title: string;
  sourceType: string;
  sourceUri: string | null;
  contentHash: string;
  status: string;
  chunkCount: number;
  errorMessage: string | null;
  createdAtUtc: string;
  updatedAtUtc: string;
}

export interface AgentKnowledgeChunkDto {
  id: string;
  chunkIndex: number;
  content: string;
  tokenCount: number;
  hasEmbedding: boolean;
  embeddingDimensions: number;
}

export interface IngestAgentKnowledgeDocumentInput {
  title: string;
  content: string;
  sourceType: string;
  sourceUri?: string | null;
}

export interface SyncKnowledgeDiagnosesResponseDto {
  totalSucceededDiagnoses: number;
  syncedCount: number;
  totalChunksCreated: number;
}

export interface AgentKnowledgeSearchInput {
  query: string;
  collectionIds?: string[] | null;
  topK: number;
}

export interface AgentKnowledgeSearchHitDto {
  chunkId: string;
  collectionId: string;
  collectionSlug: string;
  collectionName: string;
  documentId: string;
  documentTitle: string;
  sourceType: string;
  sourceUri: string | null;
  chunkIndex: number;
  content: string;
  tokenCount: number;
  vectorSimilarity: number | null;
  keywordScore: number | null;
  rrfScore: number;
}

// ── Cross-Session Long-Term Memory Center ──

export type AgentMemoryScope = 'User' | 'Shared';
export type AgentMemoryCategory = 'Preference' | 'Fact' | 'Procedure' | 'Constraint';

export interface AgentMemoryDto {
  id: string;
  scope: AgentMemoryScope | string;
  ownerUserId: string | null;
  moduleKey: string | null;
  requiredPermission: string | null;
  category: AgentMemoryCategory | string;
  content: string;
  keywords: string;
  sourceSessionId: string | null;
  importance: number;
  isPinned: boolean;
  lastAccessedAtUtc: string | null;
  createdAtUtc: string;
  updatedAtUtc: string;
  rowVersion: string;
}

export interface CreateAgentMemoryInput {
  scope: AgentMemoryScope | string;
  category: AgentMemoryCategory | string;
  content: string;
  keywords?: string | null;
  moduleKey?: string | null;
  requiredPermission?: string | null;
  importance: number;
  isPinned: boolean;
}

export interface UpdateAgentMemoryInput {
  category: AgentMemoryCategory | string;
  content: string;
  keywords: string | null;
  moduleKey: string | null;
  requiredPermission: string | null;
  importance: number;
  isPinned: boolean;
  rowVersion: string;
}

// ── Parameter-Level Dynamic Policy Guardrails ──

export type AgentGuardrailPhase = 'PreModelCall' | 'PostModelCall' | 'PreToolCall' | 'PostToolCall';
export type AgentGuardrailVerdict = 'AutoApprove' | 'RequireApproval' | 'Deny' | 'Redact';
export type AgentGuardrailEnforcementMode = 'Enforce' | 'AuditOnly';

export interface AgentGuardrailArgumentAssertionDto {
  path: string;
  operator: string;
  value?: string | null;
}

export interface AgentGuardrailConditionDto {
  matchMode: string;
  textRegex?: string | null;
  keywords?: string[] | null;
  argumentAssertions?: AgentGuardrailArgumentAssertionDto[] | null;
}

export interface AgentGuardrailRuleDto {
  id: string;
  name: string;
  description: string;
  phase: AgentGuardrailPhase | string;
  targetAgentSlug: string | null;
  toolNamePattern: string | null;
  condition: AgentGuardrailConditionDto;
  verdict: AgentGuardrailVerdict | string;
  enforcementMode: AgentGuardrailEnforcementMode | string;
  messageTemplate: string | null;
  priority: number;
  isBuiltIn: boolean;
  isEnabled: boolean;
  createdAtUtc: string;
  updatedAtUtc: string;
  rowVersion: string;
}

export interface CreateAgentGuardrailRuleInput {
  name: string;
  description: string;
  phase: AgentGuardrailPhase | string;
  targetAgentSlug: string | null;
  toolNamePattern: string | null;
  condition: AgentGuardrailConditionDto;
  verdict: AgentGuardrailVerdict | string;
  enforcementMode: AgentGuardrailEnforcementMode | string;
  messageTemplate?: string | null;
  priority: number;
  isEnabled: boolean;
}

export interface UpdateAgentGuardrailRuleInput {
  name: string;
  description: string;
  phase: AgentGuardrailPhase | string;
  targetAgentSlug: string | null;
  toolNamePattern: string | null;
  condition: AgentGuardrailConditionDto;
  verdict: AgentGuardrailVerdict | string;
  enforcementMode: AgentGuardrailEnforcementMode | string;
  messageTemplate: string | null;
  priority: number;
  isEnabled: boolean;
  rowVersion: string;
}

export interface EvaluateAgentGuardrailInput {
  phase: AgentGuardrailPhase | string;
  agentSlug?: string | null;
  toolName?: string | null;
  argumentsJson?: string | null;
  text?: string | null;
}

export interface EvaluateAgentGuardrailResponseDto {
  matched: boolean;
  matchedRuleId: string | null;
  matchedRuleName: string | null;
  verdict: string | null;
  enforcementMode: string | null;
  wouldEnforce: boolean;
  message: string | null;
  matchedDetail: string | null;
}

export interface AgentGuardrailLogDto {
  id: string;
  ruleId: string | null;
  ruleNameSnapshot: string;
  phase: string;
  verdict: string;
  enforcementMode: string;
  wasEnforced: boolean;
  userId: string | null;
  userDisplayName: string | null;
  sessionId: string | null;
  agentName: string;
  toolName: string | null;
  matchedDetail: string;
  traceId: string;
  createdAtUtc: string;
}
