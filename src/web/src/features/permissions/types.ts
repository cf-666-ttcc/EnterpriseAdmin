import type { MenuNodeType } from '@/api/types';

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
