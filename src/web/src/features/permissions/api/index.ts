import { openapiClient, unwrapOpenApi } from '@/api/openapiClient';
import type {
  AddRoleMembersInput,
  AddRoleMembersResultDto,
  CloneRoleInput,
  CreateMenuInput,
  CreateRoleInput,
  EffectivePermissionsDto,
  MenuTreeNodeDto,
  PermissionCatalogItem,
  RoleDto,
  RoleMembersPagedDto,
  RoleMembersParams,
  UpdateMenuInput,
  UpdateRoleGrantsInput,
  UpdateRoleInput,
} from '../types';

export const permissionsApi = {
  getCatalog: (signal?: AbortSignal) =>
    unwrapOpenApi<PermissionCatalogItem[]>(
      openapiClient.GET('/api/v1/permissions/catalog', { signal }),
      'GET',
    ),

  listRoles: (signal?: AbortSignal) =>
    unwrapOpenApi<RoleDto[]>(
      openapiClient.GET('/api/v1/roles', { signal }),
      'GET',
    ),

  createRole: (input: CreateRoleInput) =>
    unwrapOpenApi<RoleDto>(
      openapiClient.POST('/api/v1/roles', {
        body: {
          name: input.name,
          description: input.description ?? null,
        },
      }),
      'POST',
    ),

  updateRole: (id: string, input: UpdateRoleInput) =>
    unwrapOpenApi<RoleDto>(
      openapiClient.PATCH('/api/v1/roles/{id}', {
        params: { path: { id } },
        body: {
          description: input.description ?? null,
          rowVersion: input.rowVersion,
        },
      }),
      'PATCH',
    ),

  updateRoleGrants: (id: string, input: UpdateRoleGrantsInput) =>
    unwrapOpenApi<RoleDto>(
      openapiClient.PUT('/api/v1/roles/{id}/grants', {
        params: { path: { id } },
        body: {
          rowVersion: input.rowVersion,
          grants: input.grants.map((g) => ({
            permissionCode: g.permissionCode,
            scopeType: g.scopeType,
            includeSubDepartments: g.includeSubDepartments,
            specificDepartmentIds: g.specificDepartmentIds ?? null,
          })),
          menuIds: input.menuIds ?? null,
        },
      }),
      'PUT',
    ),

  deleteRole: (id: string, rowVersion: string) =>
    unwrapOpenApi<void>(
      openapiClient.DELETE('/api/v1/roles/{id}', {
        params: { path: { id }, query: { rowVersion } },
      }),
      'DELETE',
    ),

  cloneRole: (id: string, input: CloneRoleInput) =>
    unwrapOpenApi<RoleDto>(
      openapiClient.POST('/api/v1/roles/{id}/clone', {
        params: { path: { id } },
        body: {
          name: input.name,
          description: input.description ?? null,
          includeMenus: input.includeMenus ?? true,
        },
      }),
      'POST',
    ),

  listRoleMembers: (id: string, params: RoleMembersParams = {}, signal?: AbortSignal) =>
    unwrapOpenApi<RoleMembersPagedDto>(
      openapiClient.GET('/api/v1/roles/{id}/members', {
        params: {
          path: { id },
          query: {
            page: params.page ?? 1,
            pageSize: params.pageSize ?? 20,
            keyword: params.keyword,
            departmentId: params.departmentId,
            isActive: params.isActive,
          },
        },
        signal,
      }),
      'GET',
    ),

  addRoleMembers: (id: string, input: AddRoleMembersInput) =>
    unwrapOpenApi<AddRoleMembersResultDto>(
      openapiClient.POST('/api/v1/roles/{id}/members', {
        params: { path: { id } },
        body: {
          userIds: input.userIds,
        },
      }),
      'POST',
    ),

  removeRoleMember: (id: string, userId: string) =>
    unwrapOpenApi<void>(
      openapiClient.DELETE('/api/v1/roles/{id}/members/{userId}', {
        params: { path: { id, userId } },
      }),
      'DELETE',
    ),

  getEffectivePermissions: (userId: string, signal?: AbortSignal) =>
    unwrapOpenApi<EffectivePermissionsDto>(
      openapiClient.GET('/api/v1/permissions/effective', {
        params: { query: { userId } },
        signal,
      }),
      'GET',
    ),
};

export const menusApi = {
  getTree: (signal?: AbortSignal) =>
    unwrapOpenApi<MenuTreeNodeDto[]>(
      openapiClient.GET('/api/v1/menus/tree', { signal }),
      'GET',
    ),

  create: (input: CreateMenuInput) =>
    unwrapOpenApi<MenuTreeNodeDto>(
      openapiClient.POST('/api/v1/menus', {
        body: {
          parentId: input.parentId ?? null,
          type: input.type,
          code: input.code,
          title: input.title,
          path: input.path ?? null,
          componentKey: input.componentKey ?? null,
          icon: input.icon ?? null,
          permissionCode: input.permissionCode ?? null,
          sortOrder: input.sortOrder ?? 0,
          isVisible: input.isVisible ?? true,
          isActive: input.isActive ?? true,
          isPublic: input.isPublic ?? false,
        },
      }),
      'POST',
    ),

  update: (id: string, input: UpdateMenuInput) =>
    unwrapOpenApi<MenuTreeNodeDto>(
      openapiClient.PATCH('/api/v1/menus/{id}', {
        params: { path: { id } },
        body: {
          // Preserve undefined vs null for backend OptionalField properties
          parentId: input.parentId,
          type: input.type ?? null,
          code: input.code ?? null,
          title: input.title ?? null,
          path: input.path,
          componentKey: input.componentKey,
          icon: input.icon,
          permissionCode: input.permissionCode,
          sortOrder: input.sortOrder ?? null,
          isVisible: input.isVisible ?? null,
          isActive: input.isActive ?? null,
          isPublic: input.isPublic ?? null,
          rowVersion: input.rowVersion,
        },
      }),
      'PATCH',
    ),

  delete: (id: string) =>
    unwrapOpenApi<void>(
      openapiClient.DELETE('/api/v1/menus/{id}', {
        params: { path: { id } },
      }),
      'DELETE',
    ),
};
