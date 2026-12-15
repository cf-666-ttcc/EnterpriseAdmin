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
