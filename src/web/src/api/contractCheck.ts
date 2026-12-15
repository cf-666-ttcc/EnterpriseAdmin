/**
 * Compile-time API contract verification between ergonomic frontend DTOs (shared and feature types)
 * and schemas auto-generated from ASP.NET Core OpenAPI (`./openapi.generated.ts`).
 *
 * Run `npm run api:generate` (against a running API) or `npm run api:generate:file`
 * followed by `npm run typecheck` to catch any backend/frontend DTO drift at build time.
 *
 * This file contains only type-level assertions and emits zero runtime JavaScript.
 */
import type { components } from './openapi.generated';
import type {
  AccessibleRouteDto,
  CsrfTokenResponse,
  CurrentUser,
  PagedResult,
  UserMenuNodeDto,
} from '@/api/types';
import type { AuditEventDto } from '@/features/audit/types';
import type { BackgroundJobDto, JobEnqueuedResponse } from '@/features/jobs/types';
import type { ChangePasswordInput, LoginInput } from '@/features/auth/types';
import type {
  CreateExpenseInput,
  ExpenseActionDto,
  ExpenseActionInput,
  ExpenseExportInput,
  ExpenseImportInput,
  ExpenseImportRowInput,
  ExpenseRequestDto,
  UpdateExpenseInput,
} from '@/features/expenses/types';
import type { DashboardSummary } from '@/features/dashboard/types';
import type {
  CreateDepartmentInput,
  CreateUserInput,
  DepartmentNode,
  UpdateUserInput,
  UpdateUserRolesInput,
  UserSummaryDto,
} from '@/features/organization/types';
import type {
  CreateDictionaryTypeInput,
  DictionaryItemDto,
  DictionaryTypeDto,
  SystemSettingDto,
  UpdateDictionaryItemInput,
  UpdateSystemSettingsInput,
  UpsertDictionaryItemInput,
} from '@/features/system/types';
import type {
  CreateMenuInput,
  CreateRoleInput,
  MenuTreeNodeDto,
  PermissionCatalogItem,
  RoleDto,
  RolePermissionGrantDto,
  UpdateRoleGrantsInput,
  UpdateRoleInput,
} from '@/features/permissions/types';
import type { NotificationDto, UnreadCountResponse } from '@/features/notifications/types';
import type {
  AssetDetailDto,
  AssetSummaryDto,
  CreateAssetRequest,
  DeactivateAssetRequest,
  UpdateAssetRequest,
} from '@/features/assets/api';

type Schemas = components['schemas'];

/** Fails `tsc --noEmit` whenever `T` evaluates to `false`. */
type Expect<T extends true> = T;

/** Evaluates to `true` iff `From` is assignable to `To`, otherwise `false`. */
type IsAssignable<From, To> = [From] extends [To] ? true : false;

/**
 * Evaluates to `true` iff:
 * 1) Every server schema value can be safely consumed as the frontend DTO (no missing/incompatible fields).
 * 2) Frontend and server DTOs have the exact same set of property keys (no typos or stale fields).
 */
type IsResponseContract<FrontendDto, ServerSchema> =
  IsAssignable<ServerSchema, FrontendDto> extends true
    ? IsAssignable<keyof FrontendDto, keyof ServerSchema> extends true
      ? IsAssignable<keyof ServerSchema, keyof FrontendDto>
      : false
    : false;

/** Widen client-side string literal unions back to `string` where OpenAPI emits plain `string`. */
type Widen<T, K extends keyof T> = Omit<T, K> & Record<K, string>;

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

type IsRequestContract<FrontendInput, ServerSchema> =
  IsAssignable<keyof FrontendInput, keyof ServerSchema> extends true
    ? IsAssignable<FrontendInput, JsonRequestSchema<ServerSchema>>
    : false;

/* ==================== Response DTO Contract Checks ==================== */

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

export type _CheckExpenseRequest = Expect<
  IsResponseContract<
    Widen<ExpenseRequestDto, 'currency' | 'status'>,
    Schemas['ExpenseRequestDto']
  >
>;

export type _CheckExpenseAction = Expect<
  IsResponseContract<ExpenseActionDto, Schemas['ExpenseActionDto']>
>;

export type _CheckDashboardSummary = Expect<
  IsResponseContract<DashboardSummary, Schemas['DashboardSummaryDto']>
>;

export type _CheckAssetSummary = Expect<
  IsResponseContract<AssetSummaryDto, Schemas['AssetSummaryDto']>
>;

export type _CheckAssetDetail = Expect<
  IsResponseContract<AssetDetailDto, Schemas['AssetDetailDto']>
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

export type _CheckAuditEvent = Expect<
  IsResponseContract<AuditEventDto, Schemas['AuditEventDto']>
>;

export type _CheckBackgroundJob = Expect<
  IsResponseContract<
    Widen<BackgroundJobDto, 'status'>,
    Schemas['BackgroundJobDto']
  >
>;

export type _CheckJobEnqueued = Expect<
  IsResponseContract<JobEnqueuedResponse, Schemas['EnqueuedJobResponse']>
>;

export type _CheckDictionaryItem = Expect<
  IsResponseContract<DictionaryItemDto, Schemas['DictionaryItemDto']>
>;

export type _CheckDictionaryType = Expect<
  IsResponseContract<DictionaryTypeDto, Schemas['DictionaryTypeDto']>
>;

export type _CheckSystemSetting = Expect<
  IsResponseContract<SystemSettingDto, Schemas['SystemSettingDto']>
>;

export type _CheckNotification = Expect<
  IsResponseContract<NotificationDto, Schemas['NotificationDto']>
>;

export type _CheckUnreadCount = Expect<
  IsResponseContract<UnreadCountResponse, Schemas['UnreadCountDto']>
>;

/* ==================== Paged Envelope Contract Checks ==================== */

export type _CheckPagedUsers = Expect<
  IsResponseContract<
    PagedResult<UserSummaryDto>,
    Schemas['PagedResultOfUserSummaryDto']
  >
>;

export type _CheckPagedExpenses = Expect<
  IsResponseContract<
    PagedResult<Widen<ExpenseRequestDto, 'currency' | 'status'>>,
    Schemas['PagedResultOfExpenseRequestDto']
  >
>;

export type _CheckPagedAssets = Expect<
  IsResponseContract<PagedResult<AssetSummaryDto>, Schemas['PagedResultOfAssetSummaryDto']>
>;

export type _CheckPagedAudit = Expect<
  IsResponseContract<
    PagedResult<AuditEventDto>,
    Schemas['PagedResultOfAuditEventDto']
  >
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

/* ==================== Strict Request Payload Checks ==================== */

export type _CheckLoginInput = Expect<
  IsAssignable<LoginInput, Schemas['LoginRequest']>
>;
export type _CheckChangePasswordInput = Expect<
  IsAssignable<ChangePasswordInput, Schemas['ChangePasswordRequest']>
>;
export type _CheckCreateExpenseInput = Expect<
  IsAssignable<CreateExpenseInput, Schemas['CreateExpenseRequest']>
>;
export type _CheckUpdateExpenseInput = Expect<
  IsAssignable<UpdateExpenseInput, Schemas['UpdateExpenseRequest']>
>;
export type _CheckExpenseImportRowInput = Expect<
  IsAssignable<ExpenseImportRowInput, Schemas['ExpenseImportRowPayload']>
>;
export type _CheckCreateAssetRequest = Expect<
  IsAssignable<CreateAssetRequest, Schemas['CreateAssetRequest']>
>;
export type _CheckUpdateAssetRequest = Expect<
  IsAssignable<UpdateAssetRequest, Schemas['UpdateAssetRequest']>
>;
export type _CheckDeactivateAssetRequest = Expect<
  IsAssignable<DeactivateAssetRequest, Schemas['DeactivateAssetRequest']>
>;
export type _CheckUpsertDictionaryItemInput = Expect<
  IsAssignable<UpsertDictionaryItemInput, Schemas['CreateDictionaryItemRequest']>
>;
export type _CheckExpenseActionInput = Expect<
  IsRequestContract<ExpenseActionInput, Schemas['ExpenseActionRequest']>
>;
export type _CheckExpenseExportInput = Expect<
  IsRequestContract<ExpenseExportInput, Schemas['EnqueueExpenseExportRequest']>
>;
export type _CheckExpenseImportInput = Expect<
  IsRequestContract<ExpenseImportInput, Schemas['EnqueueExpenseImportRequest']>
>;
export type _CheckCreateDepartmentInput = Expect<
  IsRequestContract<Omit<CreateDepartmentInput, 'sortOrder'>, Omit<Schemas['CreateDepartmentRequest'], 'sortOrder'>>
>;
export type _CheckCreateUserInput = Expect<
  IsRequestContract<CreateUserInput, Schemas['CreateUserRequest']>
>;
export type _CheckUpdateUserInput = Expect<
  IsRequestContract<Omit<UpdateUserInput, 'departmentId'>, Omit<Schemas['UpdateUserRequest'], 'departmentId'>>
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
