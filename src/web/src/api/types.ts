import type { components } from '@openapi-schema';

type Schemas = components['schemas'];

/**
 * RFC 9457 / ASP.NET Core ProblemDetails contract for /api/v1 error responses.
 */
export interface ProblemDetails {
  type?: string;
  title?: string;
  status: number;
  detail?: string;
  code?: string;
  traceId?: string;
  errors?: Record<string, string[]>;
}

/**
 * Cursor-enabled endpoints return nextCursor while more results are available.
 */
export interface PagedResult<T> {
  items: T[];
  page: number;
  pageSize: number;
  total: number;
  nextCursor?: string | null;
}

export type UserMenuNodeDto = Schemas['UserMenuNodeDto'];
export type MenuNodeType = UserMenuNodeDto['type'];
export type AccessibleRouteDto = Schemas['AccessibleRouteDto'];
export type ModuleRuntimeStatus = Schemas['ModuleStatusDto']['status'];
export type PublicBrandDto = Schemas['PublicBrandDto'];
export type EnqueuedJobResponse = Schemas['EnqueuedJobResponse'];
export type StoredFileDto = Schemas['StoredFileDto'];
export type SiteDefaultsDto = Schemas['SiteDefaultsDto'];
export type UserSessionDto = Schemas['UserSessionDto'];
export type RevokeSessionsResultDto = Schemas['RevokeSessionsResultDto'];
export type RoleDto = Schemas['RoleSummaryDto'];
export type UserSummaryDto = Schemas['UserSummaryDto'];

export type DepartmentNodeDto = Omit<Schemas['DepartmentNodeDto'], 'children'> & {
  children: DepartmentNodeDto[];
};

export interface UserListParams {
  page?: number;
  pageSize?: number;
  keyword?: string;
  departmentId?: string;
  positionId?: string;
  isActive?: boolean;
  isLockedOut?: boolean;
}

/**
 * Current authenticated user, dynamic DB menus, button codes, and UI permission codes from GET /api/v1/auth/me.
 */
export type CurrentUser = Schemas['CurrentUserDto'];
export type CsrfTokenResponse = Schemas['CsrfTokenResponse'];
export type CurrencyCode = 'CNY' | 'USD' | 'EUR';
