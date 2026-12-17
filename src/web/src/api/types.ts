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

export type MenuNodeType = 'Directory' | 'Menu' | 'Button';

export interface UserMenuNodeDto {
  id: string;
  code: string;
  type: MenuNodeType;
  title: string;
  path?: string | null;
  componentKey?: string | null;
  icon?: string | null;
  sortOrder: number;
  children: UserMenuNodeDto[];
}

export interface AccessibleRouteDto {
  menuId: string;
  code: string;
  path: string;
  title: string;
  componentKey?: string | null;
  parentTitles: string[];
  isVisible: boolean;
}

export type ModuleRuntimeStatus =
  | 'Enabled'
  | 'Draining'
  | 'Disabled'
  | 'PendingRestart'
  | 'ConfigError';

export interface PublicBrandDto {
  siteName: string;
  primaryColor: string;
  logoUrl?: string | null;
  hasCustomLogo: boolean;
  defaultLocale: string;
  defaultTimezone: string;
  defaultDateFormat: string;
}

/**
 * Current authenticated user, dynamic DB menus, button codes, and UI permission codes from GET /api/v1/auth/me.
 */
export interface CurrentUser {
  id: string;
  userName: string;
  displayName: string;
  email?: string | null;
  departmentId?: string | null;
  departmentName?: string | null;
  roles: string[];
  permissions: string[];
  menus: UserMenuNodeDto[];
  buttonCodes: string[];
  accessibleRoutes: AccessibleRouteDto[];
  avatarUrl?: string | null;
  enabledModules?: string[] | null;
  moduleStates?: Record<string, string> | null;
}

export interface CsrfTokenResponse {
  token: string;
  headerName?: string;
}

export type CurrencyCode = 'CNY' | 'USD' | 'EUR';
