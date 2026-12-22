/**
 * Compile-time API contract verification between ergonomic frontend DTOs (shared and core feature types)
 * and schemas auto-generated from ASP.NET Core OpenAPI (`@openapi-schema`).
 *
 * Works against both the Framework OpenAPI schema (`openapi.framework.generated.ts`)
 * and the Full edition OpenAPI schema (`openapi.generated.ts`).
 * Example module assertions live in `./contractCheck.examples.ts`.
 *
 * This file contains only type-level assertions and emits zero runtime JavaScript.
 */
import type { components } from '@openapi-schema';
import type {
  AccessibleRouteDto,
  CsrfTokenResponse,
  CurrentUser,
  PagedResult,
  PublicBrandDto as SharedPublicBrandDto,
  UserMenuNodeDto,
} from '@/api/types';
import type {
  AccessLogDto,
  AuthLogDto,
  CorrelationFlowEdgeDto,
  CorrelationFlowGraphDto,
  CorrelationFlowNodeDto,
  CorrelationSummaryDto,
  CorrelationTimelineItemDto,
  DataChangeLogDto,
  ExceptionLogDto,
  FieldChangeLogDto,
  LogCorrelationResultDto,
  LogExportJobAcceptedDto,
  OperationLogDto,
  OperationLogExportInput,
  OutboundHttpLogDto,
  PermissionChangeLogDto,
  PolicyHitLogDto,
  SystemEventLogDto,
} from '@/features/logging/types';
import type {
  AcknowledgeAlertInput,
  AlertIncidentDetailDto,
  AlertIncidentDto,
  AlertRuleDto,
  AuditCorrelationRefDto,
  OperationalOverviewDto,
  UpdateAlertRuleInput,
} from '@/features/monitoring/types';
import type {
  BackgroundJobDto,
  CreateRecurringTaskRequest,
  RecurringTaskDto,
  RecurringTaskTemplateDto,
  UpdateRecurringTaskRequest,
} from '@/features/jobs/types';
import type { ChangePasswordInput, LoginInput } from '@/features/auth/types';
import type {
  CompleteSetupInput,
  CompleteSetupResultDto,
  SetupOptionalModuleDto,
  SetupPreflightDto,
  SetupStatusDto,
} from '@/features/setup/types';
import type {
  CreateDepartmentInput,
  CreatePositionInput,
  CreateUserInput,
  DepartmentNode,
  PositionDto,
  PositionExport,
  ResetPasswordInput,
  UserBatchInput,
  UpdatePositionInput,
  UpdateUserInput,
  UpdateUserRolesInput,
  UserAssignmentHistoryDto,
  UserSummaryDto,
} from '@/features/organization/types';
import type {
  FileLinkSummaryDto,
  FileListItemDto,
  FilePurposeSpecDto,
  FilePurposesResponseDto,
  FileStorageStatsDto,
} from '@/features/files/types';
import type {
  ClientIpInfoDto,
  CreateDictionaryTypeInput,
  DictionaryItemDto,
  DictionaryItemReferencesDto,
  DictionaryTypeDto,
  GroupedSettingItemDto,
  PatchSettingGroupInput,
  PublicBrandDto,
  RestoreSettingRevisionInput,
  RetentionPreviewDto,
  RetentionTablePreviewDto,
  RevokeSessionsResultDto,
  SessionSummaryDto,
  SettingDiffEntry,
  SettingGroupDto,
  SettingRevisionDto,
  SiteDefaultsDto,
  SystemSettingDto,
  UpdateDictionaryItemInput,
  UpdateSystemSettingsInput,
  UpsertDictionaryItemInput,
  UserSessionDto,
} from '@/features/system/types';
import type {
  AddRoleMembersInput,
  AddRoleMembersResultDto,
  CloneRoleInput,
  CreateMenuInput,
  CreateRoleInput,
  EffectiveDepartmentRefDto,
  EffectivePermissionItemDto,
  EffectivePermissionsDto,
  EffectivePermissionSourceDto,
  EffectiveRoleInfoDto,
  EffectiveUserInfoDto,
  MenuTreeNodeDto,
  PermissionCatalogItem,
  RoleDto,
  RoleMemberDto,
  RoleMembersPagedDto,
  RolePermissionGrantDto,
  UpdateRoleGrantsInput,
  UpdateRoleInput,
} from '@/features/permissions/types';
import type {
  AnnouncementSummary,
  NotificationDto,
  RecentAnnouncementDto,
  ScheduleAnnouncementInput,
  UnreadCountResponse,
} from '@/features/notifications/types';
import type {
  PatchPreferenceGroupInput,
  PersonalAuthHistoryItemDto,
  PreferenceGroupDto,
  StoredFileDto,
  UpdateAvatarInput,
  UserPreferencesDto,
  UserProfileDto,
} from '@/features/profile/types';
import type {
  ModuleStateChangePreviewDto,
  ModuleStatusDto,
  PreviewModuleStateInput,
  UpdateModuleStateInput,
} from '@/features/modules/types';
import type {
  CacheBackendStatsDto,
  CacheOperationResultDto,
  CacheOverviewDto,
  CachePreviewItemDto,
  CacheRegionDto,
  CacheRegionPreviewDto,
  EvictCacheTargetRequest,
} from '@/features/cache/types';
import type {
  AgentAlertDiagnosisDto,
  AgentApprovalDecisionItem,
  AgentAttachmentMetaDto,
  AgentCatalogItemDto,
  AgentCatalogResponseDto,
  AgentGuardrailLogDto,
  AgentGuardrailRuleDto,
  AgentKnowledgeChunkDto,
  AgentKnowledgeCollectionDto,
  AgentKnowledgeDocumentDto,
  AgentKnowledgeSearchHitDto,
  AgentKnowledgeSearchInput,
  AgentMcpDiscoveredToolDto,
  AgentMcpServerDto,
  AgentMemoryDto,
  AgentMessageDto,
  AgentOpsDigestDetailDto,
  AgentOpsDigestStageDto,
  AgentOpsDigestSummaryDto,
  AgentPendingApprovalDto,
  AgentProviderDto,
  AgentProviderOptionDto,
  AgentSessionDetailDto,
  AgentSessionSummaryDto,
  AgentSkillDto,
  AgentTodoItemDto,
  AgentToolCallTraceDto,
  AgentToolInfoDto,
  AgentUsageDailyPointDto,
  AgentUsageProviderBreakdownDto,
  AgentUsageSummaryDto,
  AgentVectorStoreStatusDto,
  CreateAgentGuardrailRuleInput,
  CreateAgentKnowledgeCollectionInput,
  CreateAgentMcpServerInput,
  CreateAgentMemoryInput,
  CreateAgentProviderInput,
  CreateAgentSessionInput,
  CreateAgentSkillInput,
  EvaluateAgentGuardrailInput,
  EvaluateAgentGuardrailResponseDto,
  IngestAgentKnowledgeDocumentInput,
  RenameAgentSessionInput,
  SendAgentMessageInput,
  SetDefaultAgentProviderInput,
  SubmitAgentApprovalInput,
  SwitchAgentSessionModeInput,
  SyncKnowledgeDiagnosesResponseDto,
  TestAgentMcpServerResponseDto,
  TestAgentProviderInput,
  TestAgentProviderResponseDto,
  TriggerAlertDiagnosisResponseDto,
  TriggerOpsDigestResponseDto,
  UpdateAgentGuardrailRuleInput,
  UpdateAgentKnowledgeCollectionInput,
  UpdateAgentMcpServerInput,
  UpdateAgentMemoryInput,
  UpdateAgentProviderInput,
  UpdateAgentSkillInput,
} from '@/features/agents/types';

type Schemas = components['schemas'];

/** Fails `tsc --noEmit` whenever `T` evaluates to `false`. */
export type Expect<T extends true> = T;

/** Evaluates to `true` iff `From` is assignable to `To`, otherwise `false`. */
export type IsAssignable<From, To> = [From] extends [To] ? true : false;

/**
 * Evaluates to `true` iff:
 * 1) Every server schema value can be safely consumed as the frontend DTO (no missing/incompatible fields).
 * 2) Frontend and server DTOs have the exact same set of property keys (no typos or stale fields).
 */
export type IsResponseContract<FrontendDto, ServerSchema> =
  IsAssignable<ServerSchema, FrontendDto> extends true
    ? IsAssignable<keyof FrontendDto, keyof ServerSchema> extends true
      ? IsAssignable<keyof ServerSchema, keyof FrontendDto>
      : false
    : false;

/** Widen client-side string literal unions back to `string` where OpenAPI emits plain `string`. */
export type Widen<T, K extends keyof T> = Omit<T, K> & Record<K, string>;

/**
 * Allows omitting JSON properties whose OpenAPI schema accepts `null` (bound as null/default by ASP.NET Core),
 * while still rejecting unknown keys or incompatible value types.
 */
type NullableKeys<T> = { [K in keyof T]-?: null extends T[K] ? K : never }[keyof T];
type JsonRequestSchema<T> = {
  [K in Exclude<keyof T, NullableKeys<T>>]: T[K];
} & {
  [K in NullableKeys<T>]?: T[K] | undefined;
};

export type IsRequestContract<FrontendInput, ServerSchema> =
  IsAssignable<keyof FrontendInput, keyof ServerSchema> extends true
    ? IsAssignable<FrontendInput, JsonRequestSchema<ServerSchema>>
    : false;

/* ==================== Core Response DTO Contract Checks ==================== */

export type _CheckAccessibleRoute = Expect<
  IsResponseContract<AccessibleRouteDto, Schemas['AccessibleRouteDto']>
>;

export type _CheckUserMenuNode = Expect<
  IsResponseContract<
    Widen<Omit<UserMenuNodeDto, 'children'>, 'type'>,
    Omit<Schemas['UserMenuNodeDto'], 'children'>
  >
>;

export type _CheckMenuTreeNode = Expect<
  IsResponseContract<
    Widen<Omit<MenuTreeNodeDto, 'children'>, 'type'>,
    Omit<Schemas['MenuTreeNodeDto'], 'children'>
  >
>;

export type _CheckCurrentUser = Expect<
  IsResponseContract<
    Omit<CurrentUser, 'menus'> & { menus: Schemas['UserMenuNodeDto'][] },
    Schemas['CurrentUserDto']
  >
>;

export type _CheckCsrfToken = Expect<
  IsAssignable<Schemas['CsrfTokenResponse'], CsrfTokenResponse>
>;

export type _CheckDepartmentNode = Expect<
  IsResponseContract<
    Omit<DepartmentNode, 'children'>,
    Omit<Schemas['DepartmentNodeDto'], 'children'>
  >
>;

export type _CheckUserSummary = Expect<
  IsResponseContract<UserSummaryDto, Schemas['UserSummaryDto']>
>;

export type _CheckPosition = Expect<
  IsResponseContract<PositionDto, Schemas['PositionDto']>
>;

export type _CheckUserAssignmentHistory = Expect<
  IsResponseContract<UserAssignmentHistoryDto, Schemas['UserAssignmentHistoryDto']>
>;

export type _CheckFilePurposeSpec = Expect<
  IsResponseContract<FilePurposeSpecDto, Schemas['FilePurposeSpecDto']>
>;

export type _CheckFilePurposesResponse = Expect<
  IsResponseContract<FilePurposesResponseDto, Schemas['FilePurposesResponseDto']>
>;

export type _CheckFileLinkSummary = Expect<
  IsResponseContract<FileLinkSummaryDto, Schemas['FileLinkSummaryDto']>
>;

export type _CheckFileListItem = Expect<
  IsResponseContract<FileListItemDto, Schemas['FileListItemDto']>
>;

export type _CheckFileStorageStats = Expect<
  IsResponseContract<FileStorageStatsDto, Schemas['FileStorageStatsDto']>
>;

export type _CheckPermissionCatalogItem = Expect<
  IsResponseContract<PermissionCatalogItem, Schemas['PermissionDefinition']>
>;

export type _CheckRoleGrant = Expect<
  IsResponseContract<
    Widen<RolePermissionGrantDto, 'scopeType'>,
    Schemas['RoleGrantDto']
  >
>;

export type _CheckRoleSummary = Expect<
  IsResponseContract<
    Omit<RoleDto, 'grants'> & { grants: Widen<RolePermissionGrantDto, 'scopeType'>[] },
    Schemas['RoleSummaryDto']
  >
>;
export type _CheckAddRoleMembersResult = Expect<
  IsResponseContract<AddRoleMembersResultDto, Schemas['AddRoleMembersResultDto']>
>;
export type _CheckRoleMember = Expect<
  IsResponseContract<RoleMemberDto, Schemas['RoleMemberDto']>
>;
export type _CheckRoleMembersPaged = Expect<
  IsResponseContract<RoleMembersPagedDto, Schemas['RoleMembersPagedDto']>
>;
export type _CheckEffectiveUserInfo = Expect<
  IsResponseContract<EffectiveUserInfoDto, Schemas['EffectiveUserInfoDto']>
>;
export type _CheckEffectiveRoleInfo = Expect<
  IsResponseContract<EffectiveRoleInfoDto, Schemas['EffectiveRoleInfoDto']>
>;
export type _CheckEffectiveDepartmentRef = Expect<
  IsResponseContract<EffectiveDepartmentRefDto, Schemas['EffectiveDepartmentRefDto']>
>;
export type _CheckEffectivePermissionSource = Expect<
  IsResponseContract<EffectivePermissionSourceDto, Schemas['EffectivePermissionSourceDto']>
>;
export type _CheckEffectivePermissionItem = Expect<
  IsResponseContract<EffectivePermissionItemDto, Schemas['EffectivePermissionItemDto']>
>;
export type _CheckEffectivePermissions = Expect<
  IsResponseContract<EffectivePermissionsDto, Schemas['EffectivePermissionsDto']>
>;

export type _CheckAccessLog = Expect<
  IsResponseContract<AccessLogDto, Schemas['AccessLogDto']>
>;
export type _CheckOperationLog = Expect<
  IsResponseContract<OperationLogDto, Schemas['OperationLogDto']>
>;
export type _CheckOperationLogExportInput = Expect<
  IsRequestContract<OperationLogExportInput, Schemas['OperationLogExportRequest']>
>;
export type _CheckLogExportAccepted = Expect<
  IsResponseContract<LogExportJobAcceptedDto, Schemas['LogExportJobAcceptedDto']>
>;
export type _CheckAuthLog = Expect<
  IsResponseContract<AuthLogDto, Schemas['AuthLogDto']>
>;
export type _CheckExceptionLog = Expect<
  IsResponseContract<ExceptionLogDto, Schemas['ExceptionLogDto']>
>;
export type _CheckDataChangeLog = Expect<
  IsResponseContract<DataChangeLogDto, Schemas['DataChangeLogDto']>
>;
export type _CheckFieldChangeLog = Expect<
  IsResponseContract<FieldChangeLogDto, Schemas['FieldChangeLogDto']>
>;
export type _CheckPermissionChangeLog = Expect<
  IsResponseContract<PermissionChangeLogDto, Schemas['PermissionChangeLogDto']>
>;
export type _CheckPolicyHitLog = Expect<
  IsResponseContract<PolicyHitLogDto, Schemas['PolicyHitLogDto']>
>;
export type _CheckOutboundHttpLog = Expect<
  IsResponseContract<OutboundHttpLogDto, Schemas['OutboundHttpLogDto']>
>;
export type _CheckSystemEventLog = Expect<
  IsResponseContract<SystemEventLogDto, Schemas['SystemEventLogDto']>
>;
export type _CheckCorrelationSummary = Expect<
  IsResponseContract<CorrelationSummaryDto, Schemas['CorrelationSummaryDto']>
>;
export type _CheckCorrelationTimelineItem = Expect<
  IsResponseContract<CorrelationTimelineItemDto, Schemas['CorrelationTimelineItemDto']>
>;
export type _CheckCorrelationFlowNode = Expect<
  IsResponseContract<CorrelationFlowNodeDto, Schemas['CorrelationFlowNodeDto']>
>;
export type _CheckCorrelationFlowEdge = Expect<
  IsResponseContract<CorrelationFlowEdgeDto, Schemas['CorrelationFlowEdgeDto']>
>;
export type _CheckCorrelationFlowGraph = Expect<
  IsResponseContract<CorrelationFlowGraphDto, Schemas['CorrelationFlowGraphDto']>
>;
export type _CheckLogCorrelationResult = Expect<
  IsResponseContract<LogCorrelationResultDto, Schemas['LogCorrelationResultDto']>
>;
export type _CheckPersonalAuthHistoryItem = Expect<
  IsResponseContract<PersonalAuthHistoryItemDto, Schemas['PersonalAuthHistoryItemDto']>
>;
export type _CheckPagedPersonalAuthHistory = Expect<
  IsResponseContract<
    PagedResult<PersonalAuthHistoryItemDto>,
    Schemas['PagedResultOfPersonalAuthHistoryItemDto']
  >
>;

export type _CheckAuditCorrelationRef = Expect<
  IsResponseContract<AuditCorrelationRefDto, Schemas['AuditCorrelationRefDto']>
>;
export type _CheckOperationalOverview = Expect<
  IsResponseContract<OperationalOverviewDto, Schemas['OperationalOverviewDto']>
>;
export type _CheckAlertIncident = Expect<
  IsResponseContract<Widen<AlertIncidentDto, 'severity'>, Schemas['AlertIncidentDto']>
>;
export type _CheckAlertIncidentDetail = Expect<
  IsResponseContract<Widen<AlertIncidentDetailDto, 'severity'>, Schemas['AlertIncidentDetailDto']>
>;
export type _CheckAlertRule = Expect<
  IsResponseContract<Widen<AlertRuleDto, 'severity'>, Schemas['AlertRuleDto']>
>;

export type _CheckBackgroundJob = Expect<
  IsResponseContract<
    Widen<BackgroundJobDto, 'status'>,
    Schemas['BackgroundJobDto']
  >
>;

export type _CheckStoredFile = Expect<
  IsResponseContract<StoredFileDto, Schemas['StoredFileDto']>
>;

export type _CheckDictionaryItem = Expect<
  IsResponseContract<DictionaryItemDto, Schemas['DictionaryItemDto']>
>;

export type _CheckDictionaryType = Expect<
  IsResponseContract<DictionaryTypeDto, Schemas['DictionaryTypeDto']>
>;

export type _CheckDictionaryItemReferences = Expect<
  IsResponseContract<DictionaryItemReferencesDto, Schemas['DictionaryItemReferencesDto']>
>;

export type _CheckSystemSetting = Expect<
  IsResponseContract<SystemSettingDto, Schemas['SystemSettingDto']>
>;

export type _CheckSiteDefaults = Expect<
  IsResponseContract<SiteDefaultsDto, Schemas['SiteDefaultsDto']>
>;

export type _CheckSharedPublicBrand = Expect<
  IsResponseContract<SharedPublicBrandDto, Schemas['PublicBrandDto']>
>;

export type _CheckFeaturePublicBrand = Expect<
  IsResponseContract<PublicBrandDto, Schemas['PublicBrandDto']>
>;

export type _CheckGroupedSettingItem = Expect<
  IsResponseContract<
    Widen<GroupedSettingItemDto, 'source'>,
    Schemas['GroupedSettingItemDto']
  >
>;

export type _CheckSettingGroup = Expect<
  IsResponseContract<
    Omit<SettingGroupDto, 'items'> & { items: Schemas['GroupedSettingItemDto'][] },
    Schemas['SettingGroupDto']
  >
>;

export type _CheckSettingDiffEntry = Expect<
  IsResponseContract<SettingDiffEntry, Schemas['SettingDiffEntry']>
>;

export type _CheckSettingRevision = Expect<
  IsResponseContract<SettingRevisionDto, Schemas['SettingRevisionDto']>
>;
export type _CheckUserSession = Expect<
  IsResponseContract<UserSessionDto, Schemas['UserSessionDto']>
>;
export type _CheckSessionSummary = Expect<
  IsResponseContract<SessionSummaryDto, Schemas['SessionSummaryDto']>
>;
export type _CheckRevokeSessionsResult = Expect<
  IsResponseContract<RevokeSessionsResultDto, Schemas['RevokeSessionsResultDto']>
>;
export type _CheckPagedUserSessions = Expect<
  IsResponseContract<PagedResult<UserSessionDto>, Schemas['PagedResultOfUserSessionDto']>
>;
export type _CheckClientIpInfo = Expect<
  IsResponseContract<ClientIpInfoDto, Schemas['ClientIpInfoDto']>
>;
export type _CheckRetentionTablePreview = Expect<
  IsResponseContract<RetentionTablePreviewDto, Schemas['RetentionTablePreviewDto']>
>;
export type _CheckRetentionPreview = Expect<
  IsResponseContract<RetentionPreviewDto, Schemas['RetentionPreviewDto']>
>;
export type _CheckSetupStatus = Expect<
  IsResponseContract<SetupStatusDto, Schemas['SetupStatusDto']>
>;
export type _CheckSetupOptionalModule = Expect<
  IsResponseContract<SetupOptionalModuleDto, Schemas['SetupOptionalModuleDto']>
>;
export type _CheckSetupPreflight = Expect<
  IsResponseContract<SetupPreflightDto, Schemas['SetupPreflightDto']>
>;
export type _CheckCompleteSetupResult = Expect<
  IsResponseContract<CompleteSetupResultDto, Schemas['CompleteSetupResultDto']>
>;
export type _CheckCompleteSetupInput = Expect<
  IsRequestContract<CompleteSetupInput, Schemas['CompleteSetupRequest']>
>;

export type _CheckNotification = Expect<
  IsResponseContract<NotificationDto, Schemas['NotificationDto']>
>;

export type _CheckRecentAnnouncement = Expect<
  IsResponseContract<RecentAnnouncementDto, Schemas['RecentAnnouncementDto']>
>;

export type _CheckUnreadCount = Expect<
  IsResponseContract<UnreadCountResponse, Schemas['UnreadCountDto']>
>;

export type _CheckUserProfile = Expect<
  IsResponseContract<UserProfileDto, Schemas['UserProfileDto']>
>;

export type _CheckPreferenceGroup = Expect<
  IsResponseContract<PreferenceGroupDto, Schemas['PreferenceGroupDto']>
>;

export type _CheckUserPreferences = Expect<
  IsResponseContract<UserPreferencesDto, Schemas['UserPreferencesDto']>
>;

/* ==================== S3 Modules Response Checks ==================== */

export type _CheckModuleStatus = Expect<
  IsResponseContract<
    Widen<ModuleStatusDto, 'status' | 'desiredStatus'>,
    Schemas['ModuleStatusDto']
  >
>;

export type _CheckModuleStateChangePreview = Expect<
  IsResponseContract<
    Widen<ModuleStateChangePreviewDto, 'currentState' | 'targetState'>,
    Schemas['ModuleStateChangePreviewDto']
  >
>;

/* ==================== Cache Management Response & Request Checks ==================== */

export type _CheckCacheBackendStats = Expect<
  IsResponseContract<CacheBackendStatsDto, Schemas['CacheBackendStatsDto']>
>;
export type _CheckCacheRegion = Expect<
  IsResponseContract<CacheRegionDto, Schemas['CacheRegionDto']>
>;
export type _CheckCacheOverview = Expect<
  IsResponseContract<CacheOverviewDto, Schemas['CacheOverviewDto']>
>;
export type _CheckCachePreviewItem = Expect<
  IsResponseContract<CachePreviewItemDto, Schemas['CachePreviewItemDto']>
>;
export type _CheckCacheRegionPreview = Expect<
  IsResponseContract<CacheRegionPreviewDto, Schemas['CacheRegionPreviewDto']>
>;
export type _CheckCacheOperationResult = Expect<
  IsResponseContract<CacheOperationResultDto, Schemas['CacheOperationResultDto']>
>;
export type _CheckEvictCacheTargetRequest = Expect<
  IsRequestContract<EvictCacheTargetRequest, Schemas['EvictCacheTargetRequest']>
>;

/* ==================== Paged Envelope Contract Checks ==================== */

export type _CheckPagedUsers = Expect<
  IsResponseContract<
    PagedResult<UserSummaryDto>,
    Schemas['PagedResultOfUserSummaryDto']
  >
>;

export type _CheckPositionExport = Expect<
  IsRequestContract<PositionExport, Schemas['PositionExport']>
>;
export type _CheckUserBatch = Expect<
  IsRequestContract<UserBatchInput, Schemas['UserBatchInput']>
>;
export type _CheckPagedAnnouncements = Expect<
  IsResponseContract<PagedResult<AnnouncementSummary>, Schemas['PagedResultOfAnnouncementSummary']>
>;

export type _CheckPagedPositions = Expect<
  IsResponseContract<
    PagedResult<PositionDto>,
    Schemas['PagedResultOfPositionDto']
  >
>;

export type _CheckPagedAssignmentHistory = Expect<
  IsResponseContract<
    PagedResult<UserAssignmentHistoryDto>,
    Schemas['PagedResultOfUserAssignmentHistoryDto']
  >
>;

export type _CheckPagedFiles = Expect<
  IsResponseContract<
    PagedResult<FileListItemDto>,
    Schemas['PagedResultOfFileListItemDto']
  >
>;

export type _CheckPagedAccessLogs = Expect<
  IsResponseContract<PagedResult<AccessLogDto>, Schemas['PagedResultOfAccessLogDto']>
>;
export type _CheckPagedOperationLogs = Expect<
  IsResponseContract<PagedResult<OperationLogDto>, Schemas['PagedResultOfOperationLogDto']>
>;
export type _CheckPagedAuthLogs = Expect<
  IsResponseContract<PagedResult<AuthLogDto>, Schemas['PagedResultOfAuthLogDto']>
>;
export type _CheckPagedExceptionLogs = Expect<
  IsResponseContract<PagedResult<ExceptionLogDto>, Schemas['PagedResultOfExceptionLogDto']>
>;
export type _CheckPagedDataChangeLogs = Expect<
  IsResponseContract<PagedResult<DataChangeLogDto>, Schemas['PagedResultOfDataChangeLogDto']>
>;
export type _CheckPagedFieldChangeLogs = Expect<
  IsResponseContract<PagedResult<FieldChangeLogDto>, Schemas['PagedResultOfFieldChangeLogDto']>
>;
export type _CheckPagedPermissionChangeLogs = Expect<
  IsResponseContract<
    PagedResult<PermissionChangeLogDto>,
    Schemas['PagedResultOfPermissionChangeLogDto']
  >
>;
export type _CheckPagedPolicyHitLogs = Expect<
  IsResponseContract<PagedResult<PolicyHitLogDto>, Schemas['PagedResultOfPolicyHitLogDto']>
>;
export type _CheckPagedOutboundHttpLogs = Expect<
  IsResponseContract<PagedResult<OutboundHttpLogDto>, Schemas['PagedResultOfOutboundHttpLogDto']>
>;
export type _CheckPagedSystemEventLogs = Expect<
  IsResponseContract<PagedResult<SystemEventLogDto>, Schemas['PagedResultOfSystemEventLogDto']>
>;

export type _CheckPagedJobs = Expect<
  IsResponseContract<
    PagedResult<Widen<BackgroundJobDto, 'status'>>,
    Schemas['PagedResultOfBackgroundJobDto']
  >
>;

export type _CheckPagedNotifications = Expect<
  IsResponseContract<
    PagedResult<NotificationDto>,
    Schemas['PagedResultOfNotificationDto']
  >
>;

export type _CheckPagedSettingRevisions = Expect<
  IsResponseContract<
    PagedResult<SettingRevisionDto>,
    Schemas['PagedResultOfSettingRevisionDto']
  >
>;

/* ==================== Strict Request Payload Checks ==================== */

export type _CheckLoginInput = Expect<
  IsAssignable<LoginInput, Schemas['LoginRequest']>
>;
export type _CheckChangePasswordInput = Expect<
  IsAssignable<ChangePasswordInput, Schemas['ChangePasswordRequest']>
>;
export type _CheckUpsertDictionaryItemInput = Expect<
  IsAssignable<UpsertDictionaryItemInput, Schemas['CreateDictionaryItemRequest']>
>;
export type _CheckUpdateAvatarInput = Expect<
  IsAssignable<UpdateAvatarInput, Schemas['UpdateAvatarRequest']>
>;
export type _CheckPatchPreferenceGroupInput = Expect<
  IsRequestContract<
    Omit<PatchPreferenceGroupInput, 'values' | 'resetToDefault'>,
    Omit<Schemas['PatchPreferenceGroupRequest'], 'values' | 'resetToDefault'>
  >
>;
export type _CheckCreateDepartmentInput = Expect<
  IsRequestContract<Omit<CreateDepartmentInput, 'sortOrder'>, Omit<Schemas['CreateDepartmentRequest'], 'sortOrder'>>
>;
export type _CheckCreatePositionInput = Expect<
  IsRequestContract<Omit<CreatePositionInput, 'sortOrder'>, Omit<Schemas['CreatePositionRequest'], 'sortOrder'>>
>;
export type _CheckUpdatePositionInput = Expect<
  IsRequestContract<
    Omit<UpdatePositionInput, 'description' | 'sortOrder' | 'category'>,
    Omit<Schemas['UpdatePositionRequest'], 'description' | 'sortOrder' | 'category'>
  >
>;
export type _CheckCreateUserInput = Expect<
  IsRequestContract<
    Omit<CreateUserInput, 'mustChangePassword'>,
    Omit<Schemas['CreateUserRequest'], 'mustChangePassword'>
  >
>;
export type _CheckResetPasswordInput = Expect<
  IsRequestContract<
    Omit<ResetPasswordInput, 'requirePasswordChange' | 'unlockAccount'>,
    Omit<Schemas['ResetPasswordRequest'], 'requirePasswordChange' | 'unlockAccount'>
  >
>;
export type _CheckUpdateUserInput = Expect<
  IsRequestContract<
    Omit<UpdateUserInput, 'departmentId' | 'positionId'>,
    Omit<Schemas['UpdateUserRequest'], 'departmentId' | 'positionId'>
  >
>;
export type _CheckUpdateUserRolesInput = Expect<
  IsRequestContract<UpdateUserRolesInput, Schemas['AssignUserRolesRequest']>
>;
export type _CheckCreateRoleInput = Expect<
  IsRequestContract<CreateRoleInput, Schemas['CreateRoleRequest']>
>;
export type _CheckUpdateRoleInput = Expect<
  IsRequestContract<UpdateRoleInput, Schemas['UpdateRoleRequest']>
>;
export type _CheckUpdateRoleGrantsInput = Expect<
  IsRequestContract<UpdateRoleGrantsInput, Schemas['UpdateRoleGrantsRequest']>
>;
export type _CheckCloneRoleInput = Expect<
  IsRequestContract<Omit<CloneRoleInput, 'includeMenus'>, Omit<Schemas['CloneRoleRequest'], 'includeMenus'>>
>;
export type _CheckAddRoleMembersInput = Expect<
  IsRequestContract<AddRoleMembersInput, Schemas['AddRoleMembersRequest']>
>;
export type _CheckCreateMenuInput = Expect<
  IsRequestContract<
    Omit<CreateMenuInput, 'sortOrder' | 'isVisible' | 'isActive' | 'isPublic'>,
    Omit<Schemas['CreateMenuRequest'], 'sortOrder' | 'isVisible' | 'isActive' | 'isPublic'>
  >
>;
export type _CheckCreateDictionaryTypeInput = Expect<
  IsRequestContract<CreateDictionaryTypeInput, Schemas['CreateDictionaryRequest']>
>;
export type _CheckUpdateDictionaryItemInput = Expect<
  IsRequestContract<UpdateDictionaryItemInput, Schemas['UpdateDictionaryItemRequest']>
>;
export type _CheckUpdateSystemSettingsInput = Expect<
  IsRequestContract<
    Omit<UpdateSystemSettingsInput, 'rowVersions'>,
    Omit<Schemas['UpdateSettingsRequest'], 'rowVersions'>
  >
>;
export type _CheckPatchSettingGroupInput = Expect<
  IsRequestContract<
    Omit<PatchSettingGroupInput, 'values'>,
    Omit<Schemas['PatchSettingGroupRequest'], 'values'>
  >
>;
export type _CheckRestoreSettingRevisionInput = Expect<
  IsRequestContract<RestoreSettingRevisionInput, Schemas['RestoreSettingRevisionRequest']>
>;
export type _CheckScheduleAnnouncementInput = Expect<
  IsRequestContract<ScheduleAnnouncementInput, Schemas['ScheduleAnnouncementInput']>
>;
export type _CheckPreviewModuleStateInput = Expect<
  IsRequestContract<PreviewModuleStateInput, Schemas['PreviewModuleStateRequest']>
>;
export type _CheckUpdateModuleStateInput = Expect<
  IsRequestContract<UpdateModuleStateInput, Schemas['UpdateModuleStateRequest']>
>;
export type _CheckRecurringTaskTemplateDto = Expect<
  IsResponseContract<RecurringTaskTemplateDto, Schemas['RecurringTaskTemplateDto']>
>;
export type _CheckRecurringTaskDto = Expect<
  IsResponseContract<RecurringTaskDto, Schemas['RecurringTaskDto']>
>;
export type _CheckCreateRecurringTaskRequest = Expect<
  IsRequestContract<CreateRecurringTaskRequest, Schemas['CreateRecurringTaskRequest']>
>;
export type _CheckUpdateRecurringTaskRequest = Expect<
  IsRequestContract<UpdateRecurringTaskRequest, Schemas['UpdateRecurringTaskRequest']>
>;
export type _CheckAcknowledgeAlertRequest = Expect<
  IsRequestContract<AcknowledgeAlertInput, Schemas['AcknowledgeAlertRequest']>
>;
export type _CheckUpdateAlertRuleRequest = Expect<
  IsRequestContract<Widen<UpdateAlertRuleInput, 'severity'>, Schemas['UpdateAlertRuleRequest']>
>;

/* ==================== Ops Agent Response & Request Checks ==================== */

export type _CheckAgentToolInfo = Expect<
  IsResponseContract<AgentToolInfoDto, Schemas['AgentToolInfoDto']>
>;
export type _CheckAgentCatalogItem = Expect<
  IsResponseContract<AgentCatalogItemDto, Schemas['AgentCatalogItemDto']>
>;
export type _CheckAgentCatalogResponse = Expect<
  IsResponseContract<AgentCatalogResponseDto, Schemas['AgentCatalogResponseDto']>
>;
export type _CheckAgentSessionSummary = Expect<
  IsResponseContract<AgentSessionSummaryDto, Schemas['AgentSessionSummaryDto']>
>;
export type _CheckAgentToolCallTrace = Expect<
  IsResponseContract<AgentToolCallTraceDto, Schemas['AgentToolCallTraceDto']>
>;
export type _CheckAgentPendingApproval = Expect<
  IsResponseContract<AgentPendingApprovalDto, Schemas['AgentPendingApprovalDto']>
>;
export type _CheckAgentMessage = Expect<
  IsResponseContract<AgentMessageDto, Schemas['AgentMessageDto']>
>;
export type _CheckAgentSessionDetail = Expect<
  IsResponseContract<Widen<AgentSessionDetailDto, 'agentMode'>, Schemas['AgentSessionDetailDto']>
>;
export type _CheckAgentProviderOption = Expect<
  IsResponseContract<AgentProviderOptionDto, Schemas['AgentProviderOptionDto']>
>;
export type _CheckAgentProvider = Expect<
  IsResponseContract<AgentProviderDto, Schemas['AgentProviderDto']>
>;
export type _CheckTestAgentProviderResponse = Expect<
  IsResponseContract<TestAgentProviderResponseDto, Schemas['TestAgentProviderResponseDto']>
>;
export type _CheckCreateAgentProviderRequest = Expect<
  IsRequestContract<CreateAgentProviderInput, Schemas['CreateAgentProviderRequest']>
>;
export type _CheckUpdateAgentProviderRequest = Expect<
  IsRequestContract<UpdateAgentProviderInput, Schemas['UpdateAgentProviderRequest']>
>;
export type _CheckSetDefaultAgentProviderRequest = Expect<
  IsRequestContract<SetDefaultAgentProviderInput, Schemas['SetDefaultAgentProviderRequest']>
>;
export type _CheckTestAgentProviderRequest = Expect<
  IsRequestContract<TestAgentProviderInput, Schemas['TestAgentProviderRequest']>
>;
export type _CheckCreateAgentSessionRequest = Expect<
  IsRequestContract<CreateAgentSessionInput, Schemas['CreateAgentSessionRequest']>
>;
export type _CheckRenameAgentSessionRequest = Expect<
  IsRequestContract<RenameAgentSessionInput, Schemas['RenameAgentSessionRequest']>
>;
export type _CheckSendAgentMessageRequest = Expect<
  IsRequestContract<SendAgentMessageInput, Schemas['SendAgentMessageRequest']>
>;
export type _CheckSwitchAgentSessionModeRequest = Expect<
  IsRequestContract<SwitchAgentSessionModeInput, Schemas['SwitchAgentSessionModeRequest']>
>;
export type _CheckAgentApprovalDecisionItem = Expect<
  IsRequestContract<AgentApprovalDecisionItem, Schemas['AgentApprovalDecisionItem']>
>;
export type _CheckSubmitAgentApprovalRequest = Expect<
  IsRequestContract<SubmitAgentApprovalInput, Schemas['SubmitAgentApprovalRequest']>
>;
export type _CheckAgentTodoItem = Expect<
  IsResponseContract<AgentTodoItemDto, Schemas['AgentTodoItemDto']>
>;
export type _CheckAgentUsageProviderBreakdown = Expect<
  IsResponseContract<AgentUsageProviderBreakdownDto, Schemas['AgentUsageProviderBreakdownDto']>
>;
export type _CheckAgentUsageDailyPoint = Expect<
  IsResponseContract<AgentUsageDailyPointDto, Schemas['AgentUsageDailyPointDto']>
>;
export type _CheckAgentUsageSummary = Expect<
  IsResponseContract<AgentUsageSummaryDto, Schemas['AgentUsageSummaryDto']>
>;
export type _CheckAgentAlertDiagnosis = Expect<
  IsResponseContract<AgentAlertDiagnosisDto, Schemas['AgentAlertDiagnosisDto']>
>;
export type _CheckTriggerAlertDiagnosisResponse = Expect<
  IsResponseContract<TriggerAlertDiagnosisResponseDto, Schemas['TriggerAlertDiagnosisResponseDto']>
>;
export type _CheckAgentMcpDiscoveredTool = Expect<
  IsResponseContract<AgentMcpDiscoveredToolDto, Schemas['AgentMcpDiscoveredToolDto']>
>;
export type _CheckAgentMcpServer = Expect<
  IsResponseContract<AgentMcpServerDto, Schemas['AgentMcpServerDto']>
>;
export type _CheckTestAgentMcpServerResponse = Expect<
  IsResponseContract<TestAgentMcpServerResponseDto, Schemas['TestAgentMcpServerResponseDto']>
>;
export type _CheckCreateAgentMcpServerRequest = Expect<
  IsRequestContract<CreateAgentMcpServerInput, Schemas['CreateAgentMcpServerRequest']>
>;
export type _CheckUpdateAgentMcpServerRequest = Expect<
  IsRequestContract<UpdateAgentMcpServerInput, Schemas['UpdateAgentMcpServerRequest']>
>;
export type _CheckAgentAttachmentMeta = Expect<
  IsResponseContract<AgentAttachmentMetaDto, Schemas['AgentAttachmentMetaDto']>
>;
export type _CheckAgentOpsDigestStage = Expect<
  IsResponseContract<AgentOpsDigestStageDto, Schemas['AgentOpsDigestStageDto']>
>;
export type _CheckAgentOpsDigestSummary = Expect<
  IsResponseContract<AgentOpsDigestSummaryDto, Schemas['AgentOpsDigestSummaryDto']>
>;
export type _CheckAgentOpsDigestDetail = Expect<
  IsResponseContract<AgentOpsDigestDetailDto, Schemas['AgentOpsDigestDetailDto']>
>;
export type _CheckTriggerOpsDigestResponse = Expect<
  IsResponseContract<TriggerOpsDigestResponseDto, Schemas['TriggerOpsDigestResponseDto']>
>;
export type _CheckAgentSkill = Expect<
  IsResponseContract<AgentSkillDto, Schemas['AgentSkillDto']>
>;
export type _CheckCreateAgentSkillRequest = Expect<
  IsRequestContract<CreateAgentSkillInput, Schemas['CreateAgentSkillRequest']>
>;
export type _CheckUpdateAgentSkillRequest = Expect<
  IsRequestContract<UpdateAgentSkillInput, Schemas['UpdateAgentSkillRequest']>
>;
export type _CheckAgentVectorStoreStatus = Expect<
  IsResponseContract<AgentVectorStoreStatusDto, Schemas['AgentVectorStoreStatusDto']>
>;
export type _CheckAgentKnowledgeCollection = Expect<
  IsResponseContract<AgentKnowledgeCollectionDto, Schemas['AgentKnowledgeCollectionDto']>
>;
export type _CheckCreateAgentKnowledgeCollectionRequest = Expect<
  IsRequestContract<CreateAgentKnowledgeCollectionInput, Schemas['CreateAgentKnowledgeCollectionRequest']>
>;
export type _CheckUpdateAgentKnowledgeCollectionRequest = Expect<
  IsRequestContract<UpdateAgentKnowledgeCollectionInput, Schemas['UpdateAgentKnowledgeCollectionRequest']>
>;
export type _CheckAgentKnowledgeDocument = Expect<
  IsResponseContract<AgentKnowledgeDocumentDto, Schemas['AgentKnowledgeDocumentDto']>
>;
export type _CheckAgentKnowledgeChunk = Expect<
  IsResponseContract<AgentKnowledgeChunkDto, Schemas['AgentKnowledgeChunkDto']>
>;
export type _CheckIngestAgentKnowledgeDocumentRequest = Expect<
  IsRequestContract<IngestAgentKnowledgeDocumentInput, Schemas['IngestAgentKnowledgeDocumentRequest']>
>;
export type _CheckSyncKnowledgeDiagnosesResponse = Expect<
  IsResponseContract<SyncKnowledgeDiagnosesResponseDto, Schemas['SyncKnowledgeDiagnosesResponseDto']>
>;
export type _CheckAgentKnowledgeSearchRequest = Expect<
  IsRequestContract<AgentKnowledgeSearchInput, Schemas['AgentKnowledgeSearchRequest']>
>;
export type _CheckAgentKnowledgeSearchHit = Expect<
  IsResponseContract<AgentKnowledgeSearchHitDto, Schemas['AgentKnowledgeSearchHitDto']>
>;
export type _CheckAgentMemory = Expect<
  IsResponseContract<AgentMemoryDto, Schemas['AgentMemoryDto']>
>;
export type _CheckCreateAgentMemoryRequest = Expect<
  IsRequestContract<CreateAgentMemoryInput, Schemas['CreateAgentMemoryRequest']>
>;
export type _CheckUpdateAgentMemoryRequest = Expect<
  IsRequestContract<UpdateAgentMemoryInput, Schemas['UpdateAgentMemoryRequest']>
>;
export type _CheckAgentGuardrailRule = Expect<
  IsResponseContract<AgentGuardrailRuleDto, Schemas['AgentGuardrailRuleDto']>
>;
export type _CheckCreateAgentGuardrailRuleRequest = Expect<
  IsRequestContract<CreateAgentGuardrailRuleInput, Schemas['CreateAgentGuardrailRuleRequest']>
>;
export type _CheckUpdateAgentGuardrailRuleRequest = Expect<
  IsRequestContract<UpdateAgentGuardrailRuleInput, Schemas['UpdateAgentGuardrailRuleRequest']>
>;
export type _CheckEvaluateAgentGuardrailRequest = Expect<
  IsRequestContract<EvaluateAgentGuardrailInput, Schemas['EvaluateAgentGuardrailRequest']>
>;
export type _CheckEvaluateAgentGuardrailResponse = Expect<
  IsResponseContract<EvaluateAgentGuardrailResponseDto, Schemas['EvaluateAgentGuardrailResponseDto']>
>;
export type _CheckAgentGuardrailLog = Expect<
  IsResponseContract<AgentGuardrailLogDto, Schemas['AgentGuardrailLogDto']>
>;
