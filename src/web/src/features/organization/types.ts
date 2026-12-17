import type { components } from '@openapi-schema';

export interface DepartmentNode {
  id: string;
  name: string;
  code: string;
  parentId?: string | null;
  isActive: boolean;
  sortOrder: number;
  rowVersion: string;
  children: DepartmentNode[];
}

export interface CreateDepartmentInput {
  name: string;
  code: string;
  parentId?: string | null;
  sortOrder?: number;
}

export interface UpdateDepartmentInput {
  rowVersion: string;
  name?: string;
  parentId?: string | null;
  isActive?: boolean;
  sortOrder?: number;
}

export interface PositionDto {
  id: string;
  code: string;
  name: string;
  description?: string | null;
  category?: string | null;
  categoryLabel?: string | null;
  departmentId: string;
  departmentName: string;
  sortOrder: number;
  isActive: boolean;
  activeUserCount: number;
  rowVersion: string;
  createdAtUtc: string;
  updatedAtUtc: string;
}

export interface PositionListParams {
  page?: number;
  pageSize?: number;
  departmentId?: string;
  isActive?: boolean;
  keyword?: string;
  category?: string;
  createdFromUtc?: string;
  createdToUtc?: string;
  sortBy?: string;
  sortDir?: string;
}

export interface CreatePositionInput {
  code: string;
  name: string;
  description?: string | null;
  category?: string | null;
  departmentId: string;
  sortOrder?: number;
}

export interface UpdatePositionInput {
  rowVersion: string;
  code?: string;
  name?: string;
  description?: string | null;
  category?: string | null;
  departmentId?: string;
  sortOrder?: number;
  isActive?: boolean;
}

export interface UserAssignmentHistoryDto {
  id: string;
  userId: string;
  fromDepartmentId?: string | null;
  fromDepartmentName?: string | null;
  toDepartmentId?: string | null;
  toDepartmentName?: string | null;
  fromPositionId?: string | null;
  fromPositionName?: string | null;
  toPositionId?: string | null;
  toPositionName?: string | null;
  reason?: string | null;
  operatorId: string;
  operatorName: string;
  batchId?: string | null;
  createdAtUtc: string;
}

export interface UserSummaryDto {
  id: string;
  userName: string;
  displayName: string;
  email?: string | null;
  departmentId?: string | null;
  departmentName?: string | null;
  positionId?: string | null;
  positionName?: string | null;
  isActive: boolean;
  roles: string[];
  createdAtUtc: string;
}

export interface UserListParams {
  page?: number;
  pageSize?: number;
  keyword?: string;
  departmentId?: string;
  positionId?: string;
  isActive?: boolean;
}

export interface CreateUserInput {
  userName: string;
  displayName: string;
  email: string;
  departmentId?: string | null;
  positionId?: string | null;
  initialPassword: string;
  roleIds?: string[];
}

export interface UpdateUserInput {
  displayName?: string;
  email?: string;
  departmentId?: string | null;
  positionId?: string | null;
  transferReason?: string | null;
}

export interface UpdateUserRolesInput {
  roleIds: string[];
}

export type ImportPreview = components['schemas']['ImportPreview'];
export type UserBatchPreview = components['schemas']['UserBatchPreview'];

export interface UserBatchInput {
  ids: string[];
  action: 'transfer' | 'enable' | 'disable';
  departmentId?: string;
  positionId?: string;
  reason?: string;
}

export interface PositionExport extends Omit<PositionListParams, 'page' | 'pageSize'> {
  mode: 'page' | 'selected' | 'all';
  ids?: string[];
  timezone?: string;
  locale?: string;
}

export type PositionTask =
  | { action: 'export'; filter: PositionExport }
  | { action: 'confirm' | 'errors'; preview: ImportPreview };
