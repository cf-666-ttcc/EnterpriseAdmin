import { openapiClient, unwrapOpenApi } from '@/api/openapiClient';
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
  ResetPasswordInput,
  UpdateDepartmentInput,
  UpdatePositionInput,
  UpdateUserInput,
  UpdateUserRolesInput,
  UserAssignmentHistoryDto,
  UserListParams,
  UserSummaryDto,
} from '../types';
import type { PagedResult } from '@/api/types';

export const organizationApi = {
  getDepartmentTree: (signal?: AbortSignal) =>
    unwrapOpenApi<DepartmentNode[]>(
      openapiClient.GET('/api/v1/departments/tree', { signal }),
      'GET',
    ),

  createDepartment: (input: CreateDepartmentInput) =>
    unwrapOpenApi<DepartmentNode>(
      openapiClient.POST('/api/v1/departments', {
        body: {
          name: input.name,
          code: input.code,
          parentId: input.parentId ?? null,
          sortOrder: input.sortOrder ?? 0,
        },
      }),
      'POST',
    ),

  updateDepartment: (id: string, input: UpdateDepartmentInput) =>
    unwrapOpenApi<DepartmentNode>(
      openapiClient.PATCH('/api/v1/departments/{id}', {
        params: { path: { id } },
        body: {
          rowVersion: input.rowVersion,
          name: input.name ?? null,
          // Preserve undefined vs null for backend OptionalField<Guid?>
          parentId: input.parentId,
          isActive: input.isActive ?? null,
          sortOrder: input.sortOrder ?? null,
        },
      }),
      'PATCH',
    ),

  positionTemplateUrl: '/api/v1/transfers/positions/template',

  previewPositions: (fileId: string) =>
    unwrapOpenApi<ImportPreview>(
      openapiClient.POST('/api/v1/imports/preview', {
        body: { fileId, version: 'positions-v1' },
      }),
      'POST',
    ),

  getPositionBatch: (id: string, signal?: AbortSignal) =>
    unwrapOpenApi<ImportPreview>(
      openapiClient.GET('/api/v1/imports/{id}', {
        params: { path: { id } },
        signal,
      }),
      'GET',
    ),

  enqueuePositionTask: (task: PositionTask) => {
    if (task.action === 'export') {
      const f = task.filter;
      return unwrapOpenApi<EnqueuedJobResponse>(
        openapiClient.POST('/api/v1/exports', {
          body: {
            mode: f.mode,
            ids: f.ids ?? null,
            departmentId: f.departmentId ?? null,
            isActive: f.isActive ?? null,
            keyword: f.keyword ?? null,
            sortBy: f.sortBy ?? null,
            sortDir: f.sortDir ?? null,
            category: f.category ?? null,
            createdFromUtc: f.createdFromUtc ?? null,
            createdToUtc: f.createdToUtc ?? null,
            timezone: f.timezone ?? null,
            locale: f.locale ?? null,
          },
        }),
        'POST',
      );
    }
    const { id, fileId, digest, version } = task.preview;
    if (task.action === 'confirm') {
      return unwrapOpenApi<EnqueuedJobResponse>(
        openapiClient.POST('/api/v1/imports/{id}/confirm', {
          params: { path: { id } },
          body: { fileId, digest, version },
        }),
        'POST',
      );
    }
    return unwrapOpenApi<EnqueuedJobResponse>(
      openapiClient.POST('/api/v1/imports/{id}/errors', {
        params: { path: { id } },
      }),
      'POST',
    );
  },

  previewUserBatch: (body: UserBatchInput) =>
    unwrapOpenApi<UserBatchPreview>(
      openapiClient.POST('/api/v1/users/batches/preview', {
        body: {
          ids: body.ids,
          action: body.action,
          departmentId: body.departmentId ?? null,
          positionId: body.positionId ?? null,
          reason: body.reason ?? null,
        },
      }),
      'POST',
    ),

  confirmUserBatch: (id: string) =>
    unwrapOpenApi<void>(
      openapiClient.POST('/api/v1/users/batches/{id}/confirm', {
        params: { path: { id } },
      }),
      'POST',
    ),

  listPositions: (params: PositionListParams, signal?: AbortSignal) =>
    unwrapOpenApi<PagedResult<PositionDto>>(
      openapiClient.GET('/api/v1/positions', {
        params: {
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
        },
        signal,
      }),
      'GET',
    ),

  getPosition: (id: string, signal?: AbortSignal) =>
    unwrapOpenApi<PositionDto>(
      openapiClient.GET('/api/v1/positions/{id}', {
        params: { path: { id } },
        signal,
      }),
      'GET',
    ),

  createPosition: (input: CreatePositionInput) =>
    unwrapOpenApi<PositionDto>(
      openapiClient.POST('/api/v1/positions', {
        body: {
          name: input.name,
          code: input.code,
          departmentId: input.departmentId,
          category: input.category ?? null,
          description: input.description ?? null,
          sortOrder: input.sortOrder ?? 0,
        },
      }),
      'POST',
    ),

  updatePosition: (id: string, input: UpdatePositionInput) =>
    unwrapOpenApi<PositionDto>(
      openapiClient.PATCH('/api/v1/positions/{id}', {
        params: { path: { id } },
        body: {
          rowVersion: input.rowVersion,
          code: input.code ?? null,
          name: input.name ?? null,
          // Preserve undefined vs null for backend OptionalField<string?>
          description: input.description,
          category: input.category,
          departmentId: input.departmentId ?? null,
          sortOrder: input.sortOrder ?? null,
          isActive: input.isActive ?? null,
        },
      }),
      'PATCH',
    ),

  listUsers: (params: UserListParams, signal?: AbortSignal) =>
    unwrapOpenApi<PagedResult<UserSummaryDto>>(
      openapiClient.GET('/api/v1/users', {
        params: {
          query: {
            page: params.page ?? 1,
            pageSize: params.pageSize ?? 20,
            keyword: params.keyword,
            departmentId: params.departmentId,
            positionId: params.positionId,
            isActive: params.isActive,
            isLockedOut: params.isLockedOut,
          },
        },
        signal,
      }),
      'GET',
    ),

  getUser: (id: string, signal?: AbortSignal) =>
    unwrapOpenApi<UserSummaryDto>(
      openapiClient.GET('/api/v1/users/{id}', {
        params: { path: { id } },
        signal,
      }),
      'GET',
    ),

  getUserAssignmentHistory: (
    id: string,
    params: { page?: number; pageSize?: number } = {},
    signal?: AbortSignal,
  ) =>
    unwrapOpenApi<PagedResult<UserAssignmentHistoryDto>>(
      openapiClient.GET('/api/v1/users/{id}/assignment-history', {
        params: {
          path: { id },
          query: {
            page: params.page ?? 1,
            pageSize: params.pageSize ?? 20,
          },
        },
        signal,
      }),
      'GET',
    ),

  createUser: (input: CreateUserInput) =>
    unwrapOpenApi<UserSummaryDto>(
      openapiClient.POST('/api/v1/users', {
        body: {
          userName: input.userName,
          displayName: input.displayName,
          email: input.email,
          initialPassword: input.initialPassword,
          departmentId: input.departmentId ?? null,
          positionId: input.positionId ?? null,
          roleIds: input.roleIds ?? null,
          mustChangePassword: input.mustChangePassword ?? true,
        },
      }),
      'POST',
    ),

  updateUser: (id: string, input: UpdateUserInput) =>
    unwrapOpenApi<UserSummaryDto>(
      openapiClient.PATCH('/api/v1/users/{id}', {
        params: { path: { id } },
        body: {
          displayName: input.displayName ?? null,
          email: input.email ?? null,
          // Preserve undefined vs null for backend OptionalField<Guid?>
          departmentId: input.departmentId,
          positionId: input.positionId,
          transferReason: input.transferReason ?? null,
        },
      }),
      'PATCH',
    ),

  disableUser: (id: string) =>
    unwrapOpenApi<void>(
      openapiClient.POST('/api/v1/users/{id}/disable', {
        params: { path: { id } },
      }),
      'POST',
    ),

  enableUser: (id: string) =>
    unwrapOpenApi<void>(
      openapiClient.POST('/api/v1/users/{id}/enable', {
        params: { path: { id } },
      }),
      'POST',
    ),

  updateUserRoles: (id: string, input: UpdateUserRolesInput) =>
    unwrapOpenApi<UserSummaryDto>(
      openapiClient.PUT('/api/v1/users/{id}/roles', {
        params: { path: { id } },
        body: input,
      }),
      'PUT',
    ),

  resetUserPassword: (id: string, input: ResetPasswordInput) =>
    unwrapOpenApi<void>(
      openapiClient.POST('/api/v1/users/{id}/reset-password', {
        params: { path: { id } },
        body: {
          newPassword: input.newPassword,
          requirePasswordChange: input.requirePasswordChange ?? true,
          unlockAccount: input.unlockAccount ?? true,
        },
      }),
      'POST',
      { suppressValidationError: true },
    ),

  unlockUser: (id: string) =>
    unwrapOpenApi<void>(
      openapiClient.POST('/api/v1/users/{id}/unlock', {
        params: { path: { id } },
      }),
      'POST',
    ),
};
