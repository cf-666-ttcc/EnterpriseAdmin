import React, { createContext, useCallback, useContext, useEffect, useMemo, useRef, useState } from 'react';
import { App as AntdApp } from 'antd';
import { useQueryClient } from '@tanstack/react-query';
import { useNavigate } from 'react-router-dom';
import { authApi } from '@/features/auth/api';
import { clearCsrfToken, configureApiClient } from '@/api/client';
import type { AccessibleRouteDto, CurrentUser, UserMenuNodeDto } from '@/api/types';
import type { LoginInput } from '@/features/auth/types';
import { findAccessibleRoute } from '@/shared/navigation';
import { useLayoutSettings } from './LayoutSettingsContext';

export type AuthStatus = 'loading' | 'authenticated' | 'unauthenticated';

interface AuthContextValue {
  status: AuthStatus;
  user: CurrentUser | null;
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
}

const AuthContext = createContext<AuthContextValue | null>(null);

export const AuthProvider: React.FC<{ children: React.ReactNode }> = ({ children }) => {
  const [status, setStatus] = useState<AuthStatus>('loading');
  const [user, setUser] = useState<CurrentUser | null>(null);
  const { message, notification } = AntdApp.useApp();
  const navigate = useNavigate();
  const queryClient = useQueryClient();
  const { bindUser } = useLayoutSettings();
  // Deduplicates concurrent 401 redirects/toasts when multiple queries fail simultaneously
  const unauthorizedHandledRef = useRef(false);

  const clearSessionState = useCallback(() => {
    bindUser(null);
    setUser(null);
    setStatus('unauthenticated');
    clearCsrfToken();
    void queryClient.cancelQueries();
    queryClient.clear();
  }, [bindUser, queryClient]);

  const refreshUser = useCallback(async (): Promise<CurrentUser | null> => {
    try {
      const me = await authApi.me();
      unauthorizedHandledRef.current = false;
      bindUser(me.id);
      setUser(me);
      setStatus('authenticated');
      return me;
    } catch {
      bindUser(null);
      setUser(null);
      setStatus('unauthenticated');
      return null;
    }
  }, [bindUser]);

  useEffect(() => {
    configureApiClient({
      onUnauthorized: () => {
        if (unauthorizedHandledRef.current) return;
        unauthorizedHandledRef.current = true;
        const from = `${window.location.pathname}${window.location.search}`;
        clearSessionState();
        message.warning('登录会话已过期或已失效，请重新登录');
        navigate('/login', {
          replace: true,
          state: from && from !== '/login' ? { from } : undefined,
        });
      },
      onBadRequest: (error) => {
        const firstFieldMsg = error.fieldErrors
          ? Object.values(error.fieldErrors).flat().find(Boolean)
          : undefined;
        message.error(firstFieldMsg || error.problem?.detail || error.problem?.title || error.message);
      },
      onForbidden: (error) => {
        message.error(error.problem?.title || '您没有执行此操作的权限');
      },
      onNotFound: (error) => {
        message.error(error.problem?.title || '目标资源不存在或无权访问');
      },
      onConflict: (error) => {
        notification.warning({
          message: error.problem?.title || '数据状态已变更',
          description:
            error.problem?.detail ||
            '当前记录可能已被其他用户修改，请刷新页面获取最新状态后再操作。',
        });
      },
      onRateLimited: (error) => {
        const waitText = error.retryAfterSeconds
          ? `请在 ${error.retryAfterSeconds} 秒后重试`
          : '请稍后重试';
        message.warning(`请求过于频繁，${waitText}`);
      },
      onServerError: (error) => {
        const traceText = error.traceId ? `（追踪编号：${error.traceId}）` : '';
        notification.error({
          message: '系统发生异常',
          description: `${error.problem?.title || '服务暂时不可用，请联系管理员'}${traceText}`,
        });
      },
      onNetworkError: (error) => {
        message.error(error.message || '网络连接异常，请检查网络后重试');
      },
    });
  }, [clearSessionState, message, navigate, notification]);

  useEffect(() => {
    let active = true;
    const controller = new AbortController();

    authApi
      .me(controller.signal)
      .then((me) => {
        if (!active) return;
        unauthorizedHandledRef.current = false;
        bindUser(me.id);
        setUser(me);
        setStatus('authenticated');
      })
      .catch(() => {
        if (!active) return;
        bindUser(null);
        setUser(null);
        setStatus('unauthenticated');
      });

    return () => {
      active = false;
      controller.abort();
    };
  }, [bindUser]);

  const login = useCallback(
    async (input: LoginInput): Promise<CurrentUser> => {
      await queryClient.cancelQueries();
      queryClient.clear();
      const me = await authApi.login(input);
      unauthorizedHandledRef.current = false;
      bindUser(me.id);
      setUser(me);
      setStatus('authenticated');
      return me;
    },
    [bindUser, queryClient],
  );

  const logout = useCallback(async () => {
    try {
      await authApi.logout();
    } finally {
      unauthorizedHandledRef.current = true;
      clearSessionState();
      navigate('/login', { replace: true });
    }
  }, [clearSessionState, navigate]);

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
    (pathname: string) => Boolean(findAccessibleRoute(accessibleRoutes, pathname)),
    [accessibleRoutes],
  );

  const value = useMemo<AuthContextValue>(
    () => ({
      status,
      user,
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
    }),
    [
      status,
      user,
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
