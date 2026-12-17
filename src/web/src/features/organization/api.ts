import { apiRequest } from '@/api/client';
import type { EnqueuedJobResponse } from '@/features/jobs/types';
import type {
  ImportPreview,
  PositionTask,
  UserBatchInput,
  UserBatchPreview,
  CreateDepartmentInput,
  CreatePositionInput,
  CreateUserInput,
  DepartmentNode,
  PositionDto,
  PositionListParams,
  UpdateDepartmentInput,
  UpdatePositionInput,
  UpdateUserInput,
  UpdateUserRolesInput,
  UserAssignmentHistoryDto,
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

  positionTemplateUrl: '/api/v1/transfers/positions/template',

  previewPositions: (fileId: string) =>
    apiRequest<ImportPreview>('/api/v1/imports/preview', {
      method: 'POST', body: { fileId, version: 'positions-v1' },
    }),

  getPositionBatch: (id: string, signal?: AbortSignal) =>
    apiRequest<ImportPreview>(`/api/v1/imports/${encodeURIComponent(id)}`, { signal }),

  enqueuePositionTask: (task: PositionTask) => {
    if (task.action === 'export') {
      return apiRequest<EnqueuedJobResponse>('/api/v1/exports', { method: 'POST', body: task.filter });
    }
    const { id, fileId, digest, version } = task.preview;
    return apiRequest<EnqueuedJobResponse>(`/api/v1/imports/${encodeURIComponent(id)}/${task.action}`, {
      method: 'POST', body: task.action === 'confirm' ? { fileId, digest, version } : undefined,
    });
  },

  previewUserBatch: (body: UserBatchInput) =>
    apiRequest<UserBatchPreview>('/api/v1/users/batches/preview', {
      method: 'POST', body, suppressValidationError: true,
    }),

  confirmUserBatch: (id: string) =>
    apiRequest<void>(`/api/v1/users/batches/${encodeURIComponent(id)}/confirm`, { method: 'POST' }),

  listPositions: (params: PositionListParams, signal?: AbortSignal) =>
    apiRequest<PagedResult<PositionDto>>('/api/v1/positions', {
      query: {
        page: params.page ?? 1,
        pageSize: params.pageSize ?? 20,
        departmentId: params.departmentId,
        isActive: params.isActive,
        keyword: params.keyword,
        category: params.category,
        createdFromUtc: params.createdFromUtc,
        createdToUtc: params.createdToUtc,
        sortBy: params.sortBy,
        sortDir: params.sortDir,
      },
      signal,
    }),

  getPosition: (id: string, signal?: AbortSignal) =>
    apiRequest<PositionDto>(`/api/v1/positions/${encodeURIComponent(id)}`, { signal }),

  createPosition: (input: CreatePositionInput) =>
    apiRequest<PositionDto>('/api/v1/positions', {
      method: 'POST',
      body: input,
      suppressValidationError: true,
    }),

  updatePosition: (id: string, input: UpdatePositionInput) =>
    apiRequest<PositionDto>(`/api/v1/positions/${encodeURIComponent(id)}`, {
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
        positionId: params.positionId,
        isActive: params.isActive,
      },
      signal,
    }),

  getUser: (id: string, signal?: AbortSignal) =>
    apiRequest<UserSummaryDto>(`/api/v1/users/${encodeURIComponent(id)}`, { signal }),

  getUserAssignmentHistory: (
    id: string,
    params: { page?: number; pageSize?: number } = {},
    signal?: AbortSignal,
  ) =>
    apiRequest<PagedResult<UserAssignmentHistoryDto>>(
      `/api/v1/users/${encodeURIComponent(id)}/assignment-history`,
      {
        query: {
          page: params.page ?? 1,
          pageSize: params.pageSize ?? 20,
        },
        signal,
      },
    ),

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
