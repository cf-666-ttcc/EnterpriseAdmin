import { apiRequest } from '@/api/client';
import type {
  CreateMenuInput,
  CreateRoleInput,
  MenuTreeNodeDto,
  PermissionCatalogItem,
  RoleDto,
  UpdateMenuInput,
  UpdateRoleGrantsInput,
  UpdateRoleInput,
} from './types';

export const permissionsApi = {
  getCatalog: (signal?: AbortSignal) =>
    apiRequest<PermissionCatalogItem[]>('/api/v1/permissions/catalog', { signal }),

  listRoles: (signal?: AbortSignal) =>
    apiRequest<RoleDto[]>('/api/v1/roles', { signal }),

  createRole: (input: CreateRoleInput) =>
    apiRequest<RoleDto>('/api/v1/roles', {
      method: 'POST',
      body: input,
      suppressValidationError: true,
    }),

  updateRole: (id: string, input: UpdateRoleInput) =>
    apiRequest<RoleDto>(`/api/v1/roles/${encodeURIComponent(id)}`, {
      method: 'PATCH',
      body: input,
      suppressValidationError: true,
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
      suppressValidationError: true,
    }),

  update: (id: string, input: UpdateMenuInput) =>
    apiRequest<MenuTreeNodeDto>(`/api/v1/menus/${encodeURIComponent(id)}`, {
      method: 'PATCH',
      body: input,
      suppressValidationError: true,
    }),

  delete: (id: string) =>
    apiRequest<void>(`/api/v1/menus/${encodeURIComponent(id)}`, {
      method: 'DELETE',
    }),
};
