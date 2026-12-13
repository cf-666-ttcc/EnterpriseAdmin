import { apiRequest, clearCsrfToken } from './client';
import type {
  AuditEventDto,
  AuditEventListParams,
  BackgroundJobDto,
  ChangePasswordInput,
  CreateDepartmentInput,
  CreateDictionaryTypeInput,
  CreateExpenseInput,
  CreateMenuInput,
  CreateRoleInput,
  CreateUserInput,
  CurrentUser,
  DashboardSummary,
  DepartmentNode,
  DictionaryItemDto,
  DictionaryTypeDto,
  ExpenseActionDto,
  ExpenseActionInput,
  ExpenseExportInput,
  ExpenseImportInput,
  ExpenseListParams,
  ExpenseRequestDto,
  JobEnqueuedResponse,
  LoginInput,
  MenuTreeNodeDto,
  NotificationDto,
  PagedResult,
  PermissionCatalogItem,
  RoleDto,
  SystemSettingDto,
  UnreadCountResponse,
  UpdateDepartmentInput,
  UpdateExpenseInput,
  UpdateMenuInput,
  UpdateRoleGrantsInput,
  UpdateRoleInput,
  UpdateSystemSettingsInput,
  UpdateUserInput,
  UpdateUserRolesInput,
  UpsertDictionaryItemInput,
  UserListParams,
  UserSummaryDto,
} from './types';

export const authApi = {
  me: (signal?: AbortSignal) =>
    apiRequest<CurrentUser>('/api/v1/auth/me', {
      signal,
      suppressUnauthorizedHandler: true,
      suppressGlobalError: true,
    }),

  login: async (input: LoginInput) => {
    const result = await apiRequest<CurrentUser>('/api/v1/auth/login', {
      method: 'POST',
      body: input,
      suppressGlobalError: true,
      suppressUnauthorizedHandler: true,
    });
    clearCsrfToken();
    return result;
  },

  logout: async () => {
    try {
      await apiRequest<void>('/api/v1/auth/logout', {
        method: 'POST',
        suppressGlobalError: true,
      });
    } finally {
      clearCsrfToken();
    }
  },

  changePassword: async (input: ChangePasswordInput) => {
    await apiRequest<void>('/api/v1/auth/change-password', {
      method: 'POST',
      body: input,
      suppressGlobalError: true,
    });
    clearCsrfToken();
  },
};

export const dashboardApi = {
  getSummary: (signal?: AbortSignal) =>
    apiRequest<DashboardSummary>('/api/v1/dashboard/summary', { signal }),
};

export const expenseApi = {
  list: (params: ExpenseListParams, signal?: AbortSignal) =>
    apiRequest<PagedResult<ExpenseRequestDto>>('/api/v1/expenses', {
      query: {
        page: params.page ?? 1,
        pageSize: params.pageSize ?? 20,
        status: params.status,
        mineOnly: params.mineOnly,
        pendingApproval: params.pendingApproval,
        keyword: params.keyword,
        sortBy: params.sortBy,
        sortDir: params.sortDir,
      },
      signal,
    }),

  getById: (id: string, signal?: AbortSignal) =>
    apiRequest<ExpenseRequestDto>(`/api/v1/expenses/${encodeURIComponent(id)}`, { signal }),

  getTimeline: (id: string, signal?: AbortSignal) =>
    apiRequest<ExpenseActionDto[]>(`/api/v1/expenses/${encodeURIComponent(id)}/timeline`, {
      signal,
    }),

  create: (input: CreateExpenseInput) =>
    apiRequest<ExpenseRequestDto>('/api/v1/expenses', {
      method: 'POST',
      body: input,
    }),

  update: (id: string, input: UpdateExpenseInput) =>
    apiRequest<ExpenseRequestDto>(`/api/v1/expenses/${encodeURIComponent(id)}`, {
      method: 'PATCH',
      body: input,
    }),

  submit: (id: string, input: ExpenseActionInput) =>
    apiRequest<ExpenseRequestDto>(`/api/v1/expenses/${encodeURIComponent(id)}/submit`, {
      method: 'POST',
      body: input,
    }),

  withdraw: (id: string, input: ExpenseActionInput) =>
    apiRequest<ExpenseRequestDto>(`/api/v1/expenses/${encodeURIComponent(id)}/withdraw`, {
      method: 'POST',
      body: input,
    }),

  approve: (id: string, input: ExpenseActionInput) =>
    apiRequest<ExpenseRequestDto>(`/api/v1/expenses/${encodeURIComponent(id)}/approve`, {
      method: 'POST',
      body: input,
    }),

  reject: (id: string, input: ExpenseActionInput & { reason: string }) =>
    apiRequest<ExpenseRequestDto>(`/api/v1/expenses/${encodeURIComponent(id)}/reject`, {
      method: 'POST',
      body: input,
    }),

  exportCsv: (input: ExpenseExportInput) =>
    apiRequest<JobEnqueuedResponse>('/api/v1/expenses/exports', {
      method: 'POST',
      body: input,
    }),

  importDrafts: (input: ExpenseImportInput) =>
    apiRequest<JobEnqueuedResponse>('/api/v1/expenses/imports', {
      method: 'POST',
      body: input,
    }),
};

export const organizationApi = {
  getDepartmentTree: (signal?: AbortSignal) =>
    apiRequest<DepartmentNode[]>('/api/v1/departments/tree', { signal }),

  createDepartment: (input: CreateDepartmentInput) =>
    apiRequest<DepartmentNode>('/api/v1/departments', {
      method: 'POST',
      body: input,
    }),

  updateDepartment: (id: string, input: UpdateDepartmentInput) =>
    apiRequest<DepartmentNode>(`/api/v1/departments/${encodeURIComponent(id)}`, {
      method: 'PATCH',
      body: input,
    }),

  listUsers: (params: UserListParams, signal?: AbortSignal) =>
    apiRequest<PagedResult<UserSummaryDto>>('/api/v1/users', {
      query: {
        page: params.page ?? 1,
        pageSize: params.pageSize ?? 20,
        keyword: params.keyword,
        departmentId: params.departmentId,
        isActive: params.isActive,
      },
      signal,
    }),

  createUser: (input: CreateUserInput) =>
    apiRequest<UserSummaryDto>('/api/v1/users', {
      method: 'POST',
      body: input,
    }),

  updateUser: (id: string, input: UpdateUserInput) =>
    apiRequest<UserSummaryDto>(`/api/v1/users/${encodeURIComponent(id)}`, {
      method: 'PATCH',
      body: input,
    }),

  disableUser: (id: string) =>
    apiRequest<void>(`/api/v1/users/${encodeURIComponent(id)}/disable`, {
      method: 'POST',
    }),

  enableUser: (id: string) =>
    apiRequest<void>(`/api/v1/users/${encodeURIComponent(id)}/enable`, {
      method: 'POST',
    }),

  updateUserRoles: (id: string, input: UpdateUserRolesInput) =>
    apiRequest<UserSummaryDto>(`/api/v1/users/${encodeURIComponent(id)}/roles`, {
      method: 'PUT',
      body: input,
    }),
};

export const permissionsApi = {
  getCatalog: (signal?: AbortSignal) =>
    apiRequest<PermissionCatalogItem[]>('/api/v1/permissions/catalog', { signal }),

  listRoles: (signal?: AbortSignal) =>
    apiRequest<RoleDto[]>('/api/v1/roles', { signal }),

  createRole: (input: CreateRoleInput) =>
    apiRequest<RoleDto>('/api/v1/roles', {
      method: 'POST',
      body: input,
    }),

  updateRole: (id: string, input: UpdateRoleInput) =>
    apiRequest<RoleDto>(`/api/v1/roles/${encodeURIComponent(id)}`, {
      method: 'PATCH',
      body: input,
    }),

  updateRoleGrants: (id: string, input: UpdateRoleGrantsInput) =>
    apiRequest<RoleDto>(`/api/v1/roles/${encodeURIComponent(id)}/grants`, {
      method: 'PUT',
      body: input,
    }),
};

export const menusApi = {
  getTree: (signal?: AbortSignal) =>
    apiRequest<MenuTreeNodeDto[]>('/api/v1/menus/tree', { signal }),

  create: (input: CreateMenuInput) =>
    apiRequest<MenuTreeNodeDto>('/api/v1/menus', {
      method: 'POST',
      body: input,
    }),

  update: (id: string, input: UpdateMenuInput) =>
    apiRequest<MenuTreeNodeDto>(`/api/v1/menus/${encodeURIComponent(id)}`, {
      method: 'PATCH',
      body: input,
    }),

  delete: (id: string) =>
    apiRequest<void>(`/api/v1/menus/${encodeURIComponent(id)}`, {
      method: 'DELETE',
    }),
};

export const auditApi = {
  list: (params: AuditEventListParams, signal?: AbortSignal) =>
    apiRequest<PagedResult<AuditEventDto>>('/api/v1/audit-events', {
      query: {
        page: params.page ?? 1,
        pageSize: params.pageSize ?? 20,
        action: params.action,
        traceId: params.traceId,
        fromUtc: params.fromUtc,
        toUtc: params.toUtc,
      },
      signal,
    }),
};

export const jobsApi = {
  list: (page = 1, pageSize = 20, signal?: AbortSignal) =>
    apiRequest<PagedResult<BackgroundJobDto>>('/api/v1/jobs', {
      query: { page, pageSize },
      signal,
    }),

  retry: (id: string) =>
    apiRequest<BackgroundJobDto>(`/api/v1/jobs/${encodeURIComponent(id)}/retry`, {
      method: 'POST',
    }),

  getResultDownloadUrl: (id: string) =>
    `/api/v1/jobs/${encodeURIComponent(id)}/result`,
};

export const systemApi = {
  listDictionaries: (signal?: AbortSignal) =>
    apiRequest<DictionaryTypeDto[]>('/api/v1/dictionaries', { signal }),

  createDictionary: (input: CreateDictionaryTypeInput) =>
    apiRequest<DictionaryTypeDto>('/api/v1/dictionaries', {
      method: 'POST',
      body: input,
    }),

  createDictionaryItem: (typeCode: string, input: UpsertDictionaryItemInput) =>
    apiRequest<DictionaryItemDto>(
      `/api/v1/dictionaries/${encodeURIComponent(typeCode)}/items`,
      {
        method: 'POST',
        body: input,
      },
    ),

  updateDictionaryItem: (typeCode: string, itemId: string, input: Partial<UpsertDictionaryItemInput>) =>
    apiRequest<DictionaryItemDto>(
      `/api/v1/dictionaries/${encodeURIComponent(typeCode)}/items/${encodeURIComponent(itemId)}`,
      {
        method: 'PATCH',
        body: input,
      },
    ),

  getSettings: (signal?: AbortSignal) =>
    apiRequest<SystemSettingDto[]>('/api/v1/settings', { signal }),

  updateSettings: (input: UpdateSystemSettingsInput) =>
    apiRequest<SystemSettingDto[]>('/api/v1/settings', {
      method: 'PATCH',
      body: input,
    }),
};

export const notificationsApi = {
  list: (page = 1, pageSize = 20, signal?: AbortSignal) =>
    apiRequest<PagedResult<NotificationDto>>('/api/v1/notifications', {
      query: { page, pageSize },
      signal,
    }),

  getUnreadCount: (signal?: AbortSignal) =>
    apiRequest<UnreadCountResponse>('/api/v1/notifications/unread-count', {
      signal,
      suppressGlobalError: true,
    }),

  markRead: (id: string) =>
    apiRequest<void>(`/api/v1/notifications/${encodeURIComponent(id)}/read`, {
      method: 'POST',
    }),
};
