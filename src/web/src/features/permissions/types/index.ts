import type { components } from '@openapi-schema';
import type { MenuNodeType } from '@/api/types';

type Schemas = components['schemas'];

export type PermissionCatalogItem = Schemas['PermissionDefinition'];
export type RolePermissionGrantDto = Schemas['RoleGrantDto'];
export type DataScopeType = RolePermissionGrantDto['scopeType'];
export type RoleDto = Schemas['RoleSummaryDto'];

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

export interface CloneRoleInput {
  name: string;
  description?: string;
  includeMenus?: boolean;
}

export interface AddRoleMembersInput {
  userIds: string[];
}

export type AddRoleMembersResultDto = Schemas['AddRoleMembersResultDto'];
export type RoleMemberDto = Schemas['RoleMemberDto'];
export type RoleMembersPagedDto = Schemas['RoleMembersPagedDto'];

export interface RoleMembersParams {
  page?: number;
  pageSize?: number;
  keyword?: string;
  departmentId?: string;
  isActive?: boolean;
}

export type EffectiveUserInfoDto = Schemas['EffectiveUserInfoDto'];
export type EffectiveRoleInfoDto = Schemas['EffectiveRoleInfoDto'];
export type EffectiveDepartmentRefDto = Schemas['EffectiveDepartmentRefDto'];
export type EffectivePermissionSourceDto = Schemas['EffectivePermissionSourceDto'];
export type EffectivePermissionItemDto = Schemas['EffectivePermissionItemDto'];
export type EffectivePermissionsDto = Schemas['EffectivePermissionsDto'];

export type MenuTreeNodeDto = Schemas['MenuTreeNodeDto'];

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
