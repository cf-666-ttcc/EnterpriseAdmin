import { createContext, useContext } from 'react';
import type { ApiError } from '@/api/client';
import type { AccessibleRouteDto, CurrentUser, UserMenuNodeDto } from '@/api/types';
import type { LoginInput } from '@/features/auth/types';

export type AuthStatus = 'loading' | 'authenticated' | 'unauthenticated' | 'error';

export interface AuthContextValue {
  status: AuthStatus;
  user: CurrentUser | null;
  authError: ApiError | Error | null;
  isRetryingAuth: boolean;
  /** True immediately after an explicit logout so RequireAuth does not carry the previous account's URL to the next login. */
  suppressReturnPath: boolean;
  /** Monotonic generation counter incremented on login/logout/401 to guard against stale in-flight writebacks. */
  sessionGeneration: number;
  permissions: Set<string>;
  buttonCodes: Set<string>;
  menus: UserMenuNodeDto[];
  accessibleRoutes: AccessibleRouteDto[];
  enabledModules: ReadonlySet<string>;
  moduleStates: Readonly<Record<string, string>>;
  hasPermission: (code: string) => boolean;
  hasAnyPermission: (codes: string[]) => boolean;
  hasButton: (code: string) => boolean;
  hasAnyButton: (codes: string[]) => boolean;
  hasMenuPath: (pathname: string) => boolean;
  isModuleEnabled: (moduleKey?: string | null) => boolean;
  getModuleState: (moduleKey: string) => string | undefined;
  login: (input: LoginInput) => Promise<CurrentUser>;
  logout: () => Promise<void>;
  handleSessionRevoked: () => void;
  refreshUser: () => Promise<CurrentUser | null>;
  retryAuth: () => Promise<CurrentUser | null>;
}

export type AuthAccessContextValue = Pick<
  AuthContextValue,
  | 'permissions'
  | 'buttonCodes'
  | 'menus'
  | 'accessibleRoutes'
  | 'enabledModules'
  | 'moduleStates'
  | 'hasPermission'
  | 'hasAnyPermission'
  | 'hasButton'
  | 'hasAnyButton'
  | 'hasMenuPath'
  | 'isModuleEnabled'
  | 'getModuleState'
>;

export const AuthContext = createContext<AuthContextValue | null>(null);
export const AuthAccessContext = createContext<AuthAccessContextValue | null>(null);

export function useAuth(): AuthContextValue {
  const ctx = useContext(AuthContext);
  if (!ctx) {
    throw new Error('useAuth must be used within AuthProvider');
  }
  return ctx;
}

/** Subscribe only to permission/menu/module state, not auth retry or session actions. */
export function useAuthAccess(): AuthAccessContextValue {
  const ctx = useContext(AuthAccessContext);
  if (!ctx) {
    throw new Error('useAuthAccess must be used within AuthProvider');
  }
  return ctx;
}
