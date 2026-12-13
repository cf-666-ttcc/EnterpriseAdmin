/**
 * RFC 9457 / ASP.NET Core ProblemDetails contract for /api/v1 error responses.
 */
export interface ProblemDetails {
  type?: string;
  title?: string;
  status: number;
  detail?: string;
  code?: string;
  traceId?: string;
  errors?: Record<string, string[]>;
}

/**
 * Paginated response contract: { items, page, pageSize, total }.
 */
export interface PagedResult<T> {
  items: T[];
  page: number;
  pageSize: number;
  total: number;
}

export type MenuNodeType = 'Directory' | 'Menu' | 'Button';

export interface UserMenuNodeDto {
  id: string;
  code: string;
  type: MenuNodeType;
  title: string;
  path?: string | null;
  componentKey?: string | null;
  icon?: string | null;
  sortOrder: number;
  children: UserMenuNodeDto[];
}

export interface AccessibleRouteDto {
  menuId: string;
  code: string;
  path: string;
  title: string;
  componentKey?: string | null;
  parentTitles: string[];
  isVisible: boolean;
}

/**
 * Current authenticated user, dynamic DB menus, button codes, and UI permission codes from GET /api/v1/auth/me.
 */
export interface CurrentUser {
  id: string;
  userName: string;
  displayName: string;
  email?: string | null;
  departmentId?: string | null;
  departmentName?: string | null;
  roles: string[];
  permissions: string[];
  menus: UserMenuNodeDto[];
  buttonCodes: string[];
  accessibleRoutes: AccessibleRouteDto[];
}

export interface CsrfTokenResponse {
  token: string;
  headerName?: string;
}

export interface LoginInput {
  userName: string;
  password: string;
}

export interface ChangePasswordInput {
  currentPassword: string;
  newPassword: string;
}

export type ExpenseStatus =
  | 'Draft'
  | 'PendingApproval'
  | 'Approved'
  | 'Rejected'
  | 'Withdrawn';

export type CurrencyCode = 'CNY' | 'USD' | 'EUR';

export interface ExpenseRequestDto {
  id: string;
  applicantId: string;
  applicantName: string;
  departmentIdSnapshot: string;
  departmentNameSnapshot: string;
  /** Decimal amount serialized as string to avoid floating-point precision loss. */
  amount: string;
  currency: CurrencyCode;
  reason: string;
  status: ExpenseStatus;
  rowVersion: string;
  createdAtUtc: string;
  updatedAtUtc: string;
  submittedAtUtc?: string | null;
}

export interface ExpenseActionDto {
  id: string;
  expenseRequestId: string;
  action: string;
  actorId: string;
  actorName: string;
  reason?: string | null;
  createdAtUtc: string;
}

export interface CreateExpenseInput {
  amount: string;
  currency: CurrencyCode;
  reason: string;
}

export interface UpdateExpenseInput {
  amount: string;
  currency: CurrencyCode;
  reason: string;
  rowVersion: string;
}

export interface ExpenseActionInput {
  rowVersion: string;
  reason?: string;
}

export interface ExpenseListParams {
  page?: number;
  pageSize?: number;
  status?: ExpenseStatus;
  mineOnly?: boolean;
  pendingApproval?: boolean;
  keyword?: string;
  sortBy?: 'createdAt' | 'updatedAt' | 'amount' | 'status';
  sortDir?: 'asc' | 'desc';
}

export interface DashboardSummary {
  pendingApprovalCount: number;
  myDraftCount: number;
  myPendingCount: number;
  myApprovedCount: number;
  visibleTotalCount: number;
  visibleTotalAmountCny: string;
}

/* ==================== Organization (Task 02) ==================== */

export interface DepartmentNode {
  id: string;
  name: string;
  code: string;
  parentId?: string | null;
  isActive: boolean;
  sortOrder: number;
  children: DepartmentNode[];
}

export interface CreateDepartmentInput {
  name: string;
  code: string;
  parentId?: string | null;
  sortOrder?: number;
}

export interface UpdateDepartmentInput {
  name?: string;
  parentId?: string | null;
  isActive?: boolean;
  sortOrder?: number;
}

export interface UserSummaryDto {
  id: string;
  userName: string;
  displayName: string;
  email?: string | null;
  departmentId?: string | null;
  departmentName?: string | null;
  isActive: boolean;
  roles: string[];
  createdAtUtc: string;
}

export interface UserListParams {
  page?: number;
  pageSize?: number;
  keyword?: string;
  departmentId?: string;
  isActive?: boolean;
}

export interface CreateUserInput {
  userName: string;
  displayName: string;
  email: string;
  departmentId?: string | null;
  initialPassword: string;
  roleIds?: string[];
}

export interface UpdateUserInput {
  displayName?: string;
  email?: string;
  departmentId?: string | null;
}

export interface UpdateUserRolesInput {
  roleIds: string[];
}

/* ==================== Permissions & Roles (Task 03) ==================== */

export type DataScopeType = 'Self' | 'Department' | 'SpecificDepartments' | 'Company';

export interface PermissionCatalogItem {
  code: string;
  resource: string;
  operation: string;
  displayName: string;
  supportsDataScope: boolean;
}

export interface RolePermissionGrantDto {
  permissionCode: string;
  scopeType: DataScopeType;
  includeSubDepartments: boolean;
  specificDepartmentIds: string[];
}

export interface RoleDto {
  id: string;
  name: string;
  description?: string | null;
  isSystemProtected: boolean;
  rowVersion: string;
  grants: RolePermissionGrantDto[];
  menuIds: string[];
}

export interface CreateRoleInput {
  name: string;
  description?: string;
}

export interface UpdateRoleInput {
  description?: string;
  rowVersion: string;
}

export interface UpdateRoleGrantsInput {
  rowVersion: string;
  grants: RolePermissionGrantDto[];
  menuIds?: string[];
}

export interface MenuTreeNodeDto {
  id: string;
  parentId?: string | null;
  type: MenuNodeType;
  code: string;
  title: string;
  path?: string | null;
  componentKey?: string | null;
  icon?: string | null;
  permissionCode?: string | null;
  supportsDataScope: boolean;
  sortOrder: number;
  isVisible: boolean;
  isActive: boolean;
  isPublic: boolean;
  isSystemProtected: boolean;
  rowVersion: string;
  children: MenuTreeNodeDto[];
}

export interface CreateMenuInput {
  parentId?: string | null;
  type: MenuNodeType;
  code: string;
  title: string;
  path?: string | null;
  componentKey?: string | null;
  icon?: string | null;
  permissionCode?: string | null;
  sortOrder?: number;
  isVisible?: boolean;
  isActive?: boolean;
  isPublic?: boolean;
}

export interface UpdateMenuInput {
  parentId?: string | null;
  type?: MenuNodeType;
  code?: string;
  title?: string;
  path?: string | null;
  componentKey?: string | null;
  icon?: string | null;
  permissionCode?: string | null;
  sortOrder?: number;
  isVisible?: boolean;
  isActive?: boolean;
  isPublic?: boolean;
  rowVersion: string;
}

/* ==================== Audit Events (Task 06) ==================== */

export interface AuditEventDto {
  id: string;
  actorId?: string | null;
  actorName?: string | null;
  action: string;
  resourceType: string;
  resourceId?: string | null;
  outcome: string;
  traceId?: string | null;
  createdAtUtc: string;
  metadataJson?: string | null;
}

export interface AuditEventListParams {
  page?: number;
  pageSize?: number;
  action?: string;
  traceId?: string;
  fromUtc?: string;
  toUtc?: string;
}

/* ==================== Files, Jobs, Import & Export (Task 07) ==================== */

export type JobStatus = 'Pending' | 'Running' | 'Succeeded' | 'Failed';

export interface BackgroundJobDto {
  id: string;
  jobType: string;
  status: JobStatus;
  progress: number;
  attempts: number;
  maxAttempts: number;
  resultFileId?: string | null;
  errorMessage?: string | null;
  createdAtUtc: string;
  updatedAtUtc: string;
}

export interface JobEnqueuedResponse {
  jobId: string;
  statusUrl: string;
}

export interface ExpenseExportInput {
  status?: ExpenseStatus;
  mineOnly?: boolean;
  keyword?: string;
}

export interface ExpenseImportRowInput {
  rowNumber: number;
  amount: string;
  currency: CurrencyCode;
  reason: string;
}

export interface ExpenseImportInput {
  batchKey?: string;
  rows: ExpenseImportRowInput[];
}

/* ==================== Dictionaries, Settings & Notifications (Task 08) ==================== */

export interface DictionaryItemDto {
  id: string;
  value: string;
  label: string;
  sortOrder: number;
  isActive: boolean;
}

export interface DictionaryTypeDto {
  id: string;
  code: string;
  name: string;
  description?: string | null;
  isActive: boolean;
  items: DictionaryItemDto[];
}

export interface CreateDictionaryTypeInput {
  code: string;
  name: string;
  description?: string;
}

export interface UpsertDictionaryItemInput {
  value: string;
  label: string;
  sortOrder: number;
  isActive: boolean;
}

export interface SystemSettingDto {
  key: string;
  value: string;
  valueType: string;
  description?: string | null;
  updatedAtUtc?: string | null;
}

export interface UpdateSystemSettingsInput {
  settings: Record<string, string>;
}

export interface NotificationDto {
  id: string;
  title: string;
  linkUrl?: string | null;
  isRead: boolean;
  createdAtUtc: string;
  readAtUtc?: string | null;
}

export interface UnreadCountResponse {
  count: number;
}
