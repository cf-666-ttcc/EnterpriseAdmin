import React, { createContext, useCallback, useContext, useEffect, useMemo, useState } from 'react';
import { App as AntdApp } from 'antd';
import { useNavigate } from 'react-router-dom';
import { authApi } from '@/api/endpoints';
import { clearCsrfToken, configureApiClient } from '@/api/client';
import type { CurrentUser, LoginInput } from '@/api/types';
import { queryClient } from './queryClient';

export type AuthStatus = 'loading' | 'authenticated' | 'unauthenticated';

interface AuthContextValue {
  status: AuthStatus;
  user: CurrentUser | null;
  permissions: Set<string>;
  hasPermission: (code: string) => boolean;
  hasAnyPermission: (codes: string[]) => boolean;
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

  const clearSessionState = useCallback(() => {
    setUser(null);
    setStatus('unauthenticated');
    clearCsrfToken();
    queryClient.clear();
  }, []);

  const refreshUser = useCallback(async (): Promise<CurrentUser | null> => {
    try {
      const me = await authApi.me();
      setUser(me);
      setStatus('authenticated');
      return me;
    } catch {
      setUser(null);
      setStatus('unauthenticated');
      return null;
    }
  }, []);

  useEffect(() => {
    configureApiClient({
      onUnauthorized: () => {
        clearSessionState();
        message.warning('登录会话已过期或已失效，请重新登录');
        navigate('/login', { replace: true });
      },
      onForbidden: (error) => {
        message.error(error.problem?.title || '您没有执行此操作的权限');
      },
      onConflict: (error) => {
        notification.warning({
          message: error.problem?.title || '数据状态已变更',
          description: '当前记录可能已被其他用户修改，请刷新页面获取最新状态后再操作。',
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
    });
  }, [clearSessionState, message, navigate, notification]);

  useEffect(() => {
    let active = true;
    const controller = new AbortController();

    authApi
      .me(controller.signal)
      .then((me) => {
        if (!active) return;
        setUser(me);
        setStatus('authenticated');
      })
      .catch(() => {
        if (!active) return;
        setUser(null);
        setStatus('unauthenticated');
      });

    return () => {
      active = false;
      controller.abort();
    };
  }, []);

  const login = useCallback(async (input: LoginInput): Promise<CurrentUser> => {
    // Clear any cached data from a previous user before logging in
    queryClient.clear();
    const me = await authApi.login(input);
    setUser(me);
    setStatus('authenticated');
    return me;
  }, []);

  const logout = useCallback(async () => {
    try {
      await authApi.logout();
    } finally {
      clearSessionState();
      navigate('/login', { replace: true });
    }
  }, [clearSessionState, navigate]);

  const permissions = useMemo(() => new Set(user?.permissions ?? []), [user]);

  const hasPermission = useCallback(
    (code: string) => permissions.has(code),
    [permissions],
  );

  const hasAnyPermission = useCallback(
    (codes: string[]) => codes.some((code) => permissions.has(code)),
    [permissions],
  );

  const value = useMemo<AuthContextValue>(
    () => ({
      status,
      user,
      permissions,
      hasPermission,
      hasAnyPermission,
      login,
      logout,
      refreshUser,
    }),
    [status, user, permissions, hasPermission, hasAnyPermission, login, logout, refreshUser],
  );

  return <AuthContext.Provider value={value}>{children}</AuthContext.Provider>;
};

export function useAuth(): AuthContextValue {
  const ctx = useContext(AuthContext);
  if (!ctx) {
    throw new Error('useAuth must be used within AuthProvider');
  }
  return ctx;
}
