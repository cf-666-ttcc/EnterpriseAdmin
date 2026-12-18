import type { components } from '@openapi-schema';

type Schemas = components['schemas'];

export type DepartmentNode = Omit<Schemas['DepartmentNodeDto'], 'children'> & {
  children: DepartmentNode[];
};

export interface CreateDepartmentInput {
  name: string;
  code: string;
  parentId?: string | null;
  sortOrder?: number;
}

// Plain JSON patch payload (backend OptionalFieldJsonConverter accepts omitted keys vs null)
export interface UpdateDepartmentInput {
  rowVersion: string;
  name?: string;
  parentId?: string | null;
  isActive?: boolean;
  sortOrder?: number;
}

export type PositionDto = Schemas['PositionDto'];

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

export type UserAssignmentHistoryDto = Schemas['UserAssignmentHistoryDto'];
export type UserSummaryDto = Schemas['UserSummaryDto'];

export interface UserListParams {
  page?: number;
  pageSize?: number;
  keyword?: string;
  departmentId?: string;
  positionId?: string;
  isActive?: boolean;
  isLockedOut?: boolean;
}

export interface CreateUserInput {
  userName: string;
  displayName: string;
  email: string;
  departmentId?: string | null;
  positionId?: string | null;
  initialPassword: string;
  roleIds?: string[];
  mustChangePassword?: boolean;
}

export interface ResetPasswordInput {
  newPassword: string;
  requirePasswordChange?: boolean;
  unlockAccount?: boolean;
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

export type ImportPreview = Schemas['ImportPreview'];
export type UserBatchPreview = Schemas['UserBatchPreview'];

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
