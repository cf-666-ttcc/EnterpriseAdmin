import React, { createContext, useCallback, useContext, useEffect, useMemo, useRef, useState } from 'react';
import { App as AntdApp } from 'antd';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { useNavigate } from 'react-router-dom';
import { authApi } from '@/features/auth/api';
import { authKeys } from '@/features/auth/queryKeys';
import { ApiError, clearCsrfToken, configureApiClient } from '@/api/client';
import type { AccessibleRouteDto, CurrentUser, UserMenuNodeDto } from '@/api/types';
import type { LoginInput } from '@/features/auth/types';
import {
  findAccessibleRoute,
  hasAccessibleRoutePattern,
  isSafeReturnPath,
} from '@/shared/navigation';
import { findFeatureRoute } from './features';
import { useLayoutSettings } from './LayoutSettingsContext';

export type AuthStatus = 'loading' | 'authenticated' | 'unauthenticated' | 'error';

interface AuthContextValue {
  status: AuthStatus;
  user: CurrentUser | null;
  authError: ApiError | Error | null;
  isRetryingAuth: boolean;
  /** True immediately after an explicit logout so RequireAuth does not carry the previous account's URL to the next login. */
  suppressReturnPath: boolean;
  permissions: Set<string>;
  buttonCodes: Set<string>;
  menus: UserMenuNodeDto[];
  accessibleRoutes: AccessibleRouteDto[];
  hasPermission: (code: string) => boolean;
  hasAnyPermission: (codes: string[]) => boolean;
  hasButton: (code: string) => boolean;
  hasAnyButton: (codes: string[]) => boolean;
  hasMenuPath: (pathname: string) => boolean;
  login: (input: LoginInput) => Promise<CurrentUser>;
  logout: () => Promise<void>;
  refreshUser: () => Promise<CurrentUser | null>;
  retryAuth: () => Promise<CurrentUser | null>;
}

const AuthContext = createContext<AuthContextValue | null>(null);

export const AuthProvider: React.FC<{ children: React.ReactNode }> = ({ children }) => {
  const { message, notification } = AntdApp.useApp();
  const navigate = useNavigate();
  const queryClient = useQueryClient();
  const { bindUser } = useLayoutSettings();
  // Deduplicates concurrent 401 redirects/toasts when multiple queries fail simultaneously
  const unauthorizedHandledRef = useRef(false);
  const [suppressReturnPath, setSuppressReturnPath] = useState(false);

  const meQuery = useQuery<CurrentUser | null, ApiError>({
    queryKey: authKeys.me,
    queryFn: async ({ signal }) => {
      try {
        const me = await authApi.me(signal);
        unauthorizedHandledRef.current = false;
        return me;
      } catch (err) {
        if (err instanceof ApiError && err.status === 401) {
          return null;
        }
        throw err;
      }
    },
    staleTime: 60_000,
    retry: false,
  });

  const status: AuthStatus = meQuery.isPending
    ? 'loading'
    : meQuery.isError && !meQuery.data
      ? 'error'
      : meQuery.data
        ? 'authenticated'
        : 'unauthenticated';

  const user = status === 'authenticated' ? (meQuery.data ?? null) : null;
  const authError = status === 'error' ? (meQuery.error ?? null) : null;

  useEffect(() => {
    bindUser(user?.id ?? null);
  }, [bindUser, user?.id]);

  const clearSessionState = useCallback(() => {
    bindUser(null);
    clearCsrfToken();
    void queryClient.cancelQueries();
    queryClient.clear();
    queryClient.setQueryData<CurrentUser | null>(authKeys.me, null);
  }, [bindUser, queryClient]);

  const refreshUser = useCallback(async (): Promise<CurrentUser | null> => {
    const result = await meQuery.refetch();
    if (result.error) {
      return null;
    }
    const me = result.data ?? null;
    if (me) {
      unauthorizedHandledRef.current = false;
    }
    bindUser(me?.id ?? null);
    return me;
  }, [bindUser, meQuery]);

  const retryAuth = useCallback(async (): Promise<CurrentUser | null> => {
    const result = await meQuery.refetch();
    return result.data ?? null;
  }, [meQuery]);

  useEffect(() => {
    configureApiClient({
      onUnauthorized: () => {
        if (unauthorizedHandledRef.current) return;
        unauthorizedHandledRef.current = true;
        setSuppressReturnPath(false);
        const from = `${window.location.pathname}${window.location.search}`;
        clearSessionState();
        message.warning({
          key: 'api-error-401',
          content: '登录会话已过期或已失效，请重新登录',
        });
        navigate('/login', {
          replace: true,
          state: isSafeReturnPath(from) ? { from } : undefined,
        });
      },
      onBadRequest: (error) => {
        const firstFieldMsg = error.fieldErrors
          ? Object.values(error.fieldErrors).flat().find(Boolean)
          : undefined;
        const detail = firstFieldMsg || error.problem?.detail || error.problem?.title || error.message;
        const traceText = error.traceId ? `（追踪编号：${error.traceId}）` : '';
        message.error({
          key: `api-error-400-${error.code ?? detail}`,
          content: `${detail}${traceText}`,
        });
      },
      onForbidden: (error) => {
        const detail = error.problem?.detail || error.problem?.title || '您没有执行此操作的权限';
        message.error({
          key: `api-error-403-${error.code ?? detail}`,
          content: detail,
        });
      },
      onNotFound: (error) => {
        const detail = error.problem?.detail || error.problem?.title || '目标资源不存在或无权访问';
        message.error({
          key: `api-error-404-${error.code ?? detail}`,
          content: detail,
        });
      },
      onConflict: (error) => {
        const traceText = error.traceId ? `（追踪编号：${error.traceId}）` : '';
        notification.warning({
          key: `api-error-409-${error.code ?? 'conflict'}`,
          message: error.problem?.title || '数据状态已变更',
          description: `${
            error.problem?.detail ||
            '当前记录可能已被其他用户修改，请刷新页面获取最新状态后再操作。'
          }${traceText}`,
        });
      },
      onRateLimited: (error) => {
        const waitText = error.retryAfterSeconds
          ? `请在 ${error.retryAfterSeconds} 秒后重试`
          : '请稍后重试';
        message.warning({
          key: 'api-error-429',
          content: `请求过于频繁，${waitText}`,
        });
      },
      onServerError: (error) => {
        const codeText = error.code ? `[${error.code}] ` : '';
        const traceText = error.traceId ? `（追踪编号：${error.traceId}）` : '';
        notification.error({
          key: `api-error-5xx-${error.traceId ?? error.code ?? error.status}`,
          message: '系统发生异常',
          description: `${codeText}${error.problem?.title || '服务暂时不可用，请联系管理员'}${traceText}`,
        });
      },
      onNetworkError: (error) => {
        message.error({
          key: 'api-error-network',
          content: error.message || '网络连接异常，请检查网络后重试',
        });
      },
    });
  }, [clearSessionState, message, navigate, notification]);

  const login = useCallback(
    async (input: LoginInput): Promise<CurrentUser> => {
      await queryClient.cancelQueries();
      queryClient.clear();
      const me = await authApi.login(input);
      unauthorizedHandledRef.current = false;
      setSuppressReturnPath(false);
      bindUser(me.id);
      queryClient.setQueryData<CurrentUser | null>(authKeys.me, me);
      return me;
    },
    [bindUser, queryClient],
  );

  const logout = useCallback(async () => {
    try {
      await authApi.logout();
    } finally {
      unauthorizedHandledRef.current = true;
      setSuppressReturnPath(true);
      await queryClient.cancelQueries();
      bindUser(null);
      clearCsrfToken();
      queryClient.clear();
      queryClient.setQueryData<CurrentUser | null>(authKeys.me, null);
      navigate('/login', { replace: true, state: null });
    }
  }, [bindUser, navigate, queryClient]);

  const permissions = useMemo(() => new Set(user?.permissions ?? []), [user]);
  const buttonCodes = useMemo(() => new Set(user?.buttonCodes ?? []), [user]);
  const menus = useMemo(() => user?.menus ?? [], [user]);
  const accessibleRoutes = useMemo(() => user?.accessibleRoutes ?? [], [user]);

  const hasPermission = useCallback(
    (code: string) => permissions.has(code),
    [permissions],
  );

  const hasAnyPermission = useCallback(
    (codes: string[]) => codes.some((code) => permissions.has(code)),
    [permissions],
  );

  const hasButton = useCallback(
    (code: string) => buttonCodes.has(code),
    [buttonCodes],
  );

  const hasAnyButton = useCallback(
    (codes: string[]) => codes.some((code) => buttonCodes.has(code)),
    [buttonCodes],
  );

  const hasMenuPath = useCallback(
    (pathname: string) => {
      if (hasAccessibleRoutePattern(accessibleRoutes, pathname)) return true;
      const registered = findFeatureRoute(pathname);
      if (registered && !registered.path.includes(':')) {
        return false;
      }
      return Boolean(findAccessibleRoute(accessibleRoutes, pathname));
    },
    [accessibleRoutes],
  );

  const value = useMemo<AuthContextValue>(
    () => ({
      status,
      user,
      authError,
      isRetryingAuth: meQuery.isFetching,
      suppressReturnPath,
      permissions,
      buttonCodes,
      menus,
      accessibleRoutes,
      hasPermission,
      hasAnyPermission,
      hasButton,
      hasAnyButton,
      hasMenuPath,
      login,
      logout,
      refreshUser,
      retryAuth,
    }),
    [
      status,
      user,
      authError,
      meQuery.isFetching,
      suppressReturnPath,
      permissions,
      buttonCodes,
      menus,
      accessibleRoutes,
      hasPermission,
      hasAnyPermission,
      hasButton,
      hasAnyButton,
      hasMenuPath,
      login,
      logout,
      refreshUser,
      retryAuth,
    ],
  );

  return <AuthContext.Provider value={value}>{children}</AuthContext.Provider>;
};

// eslint-disable-next-line react-refresh/only-export-components
export function useAuth(): AuthContextValue {
  const ctx = useContext(AuthContext);
  if (!ctx) {
    throw new Error('useAuth must be used within AuthProvider');
  }
  return ctx;
}
