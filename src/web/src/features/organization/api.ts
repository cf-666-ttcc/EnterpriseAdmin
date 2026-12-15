import { apiRequest } from '@/api/client';
import type {
  CreateDepartmentInput,
  CreateUserInput,
  DepartmentNode,
  UpdateDepartmentInput,
  UpdateUserInput,
  UpdateUserRolesInput,
  UserListParams,
  UserSummaryDto,
} from './types';
import type { PagedResult } from '@/api/types';

export const organizationApi = {
  getDepartmentTree: (signal?: AbortSignal) =>
    apiRequest<DepartmentNode[]>('/api/v1/departments/tree', { signal }),

  createDepartment: (input: CreateDepartmentInput) =>
    apiRequest<DepartmentNode>('/api/v1/departments', {
      method: 'POST',
      body: input,
      suppressValidationError: true,
    }),

  updateDepartment: (id: string, input: UpdateDepartmentInput) =>
    apiRequest<DepartmentNode>(`/api/v1/departments/${encodeURIComponent(id)}`, {
      method: 'PATCH',
      body: input,
      suppressValidationError: true,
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
      suppressValidationError: true,
    }),

  updateUser: (id: string, input: UpdateUserInput) =>
    apiRequest<UserSummaryDto>(`/api/v1/users/${encodeURIComponent(id)}`, {
      method: 'PATCH',
      body: input,
      suppressValidationError: true,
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
