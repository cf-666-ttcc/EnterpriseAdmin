import React, { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { App as AntdApp } from 'antd';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { useNavigate } from 'react-router-dom';
import { authApi } from '@/features/auth/api';
import { authKeys } from '@/features/auth/api/queryKeys';
import { ApiError, clearCsrfToken, configureApiClient } from '@/api/client';
import type { CurrentUser } from '@/api/types';
import type { LoginInput } from '@/features/auth/types';
import {
  findAccessibleRoute,
  hasAccessibleRoutePattern,
  isSafeReturnPath,
} from '@/shared/utils/navigation';
import { translate } from '@/shared/i18n';
import { findFeatureRoute } from '../router/features';
import { AuthAccessContext, AuthContext, type AuthAccessContextValue, type AuthContextValue, type AuthStatus } from './AuthContext';
import { useLayoutSettings } from './LayoutSettingsContext';
import { brandKeys } from './BrandContext';
import { setupKeys } from '@/features/setup/api';

function isExactQueryKey(queryKey: readonly unknown[], target: readonly unknown[]): boolean {
  return queryKey.length === target.length && target.every((part, index) => queryKey[index] === part);
}

function isBrandQueryKey(queryKey: readonly unknown[]): boolean {
  return isExactQueryKey(queryKey, brandKeys.public);
}

function isPersistentRootQueryKey(queryKey: readonly unknown[]): boolean {
  return (
    isBrandQueryKey(queryKey) ||
    isExactQueryKey(queryKey, setupKeys.status) ||
    isExactQueryKey(queryKey, authKeys.me)
  );
}

export const AuthProvider: React.FC<{ children: React.ReactNode }> = ({ children }) => {
  const { message } = AntdApp.useApp();
  const navigate = useNavigate();
  const queryClient = useQueryClient();
  const { bindUser } = useLayoutSettings();
  // Deduplicates concurrent 401 redirects/toasts when multiple queries fail simultaneously
  const unauthorizedHandledRef = useRef(false);
  const [suppressReturnPath, setSuppressReturnPath] = useState(false);
  const [sessionGeneration, setSessionGeneration] = useState(0);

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

  // Remove all user-scoped queries while keeping permanently mounted root queries
  // (authKeys.me & brandKeys.public) attached to their active TanStack Query observers.
  const clearScopedSessionCache = useCallback(() => {
    queryClient.removeQueries({
      predicate: (query) => !isPersistentRootQueryKey(query.queryKey),
    });
    queryClient.getMutationCache().clear();
  }, [queryClient]);

  const clearSessionState = useCallback(() => {
    setSessionGeneration((g) => g + 1);
    bindUser(null);
    clearCsrfToken();
    void queryClient.cancelQueries({
      predicate: (query) => !isBrandQueryKey(query.queryKey),
    });
    clearScopedSessionCache();
    queryClient.setQueryData<CurrentUser | null>(authKeys.me, null);
  }, [bindUser, clearScopedSessionCache, queryClient]);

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
          content: translate('auth.sessionExpired'),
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
        const detail = firstFieldMsg || error.localizedMessage;
        const traceText = error.traceId ? translate('errors.traceParen', { traceId: error.traceId }) : '';
        message.error({
          key: `api-error-400-${error.code ?? detail}`,
          content: `${detail}${traceText}`,
        });
      },
      onForbidden: (error) => {
        if (error.code === 'PASSWORD_CHANGE_REQUIRED') {
          message.warning({
            key: 'api-error-password-change-required',
            content: translate('errors.PASSWORD_CHANGE_REQUIRED'),
          });
          void refreshUser();
          navigate('/force-change-password', { replace: true });
          return;
        }
        if (error.code === 'MODULE_DISABLED') {
          message.warning({
            key: 'api-error-module-disabled',
            content: translate('errors.moduleDisabledToast'),
          });
          void refreshUser();
          return;
        }
        const detail = error.localizedMessage || translate('errors.forbiddenDefault');
        message.error({
          key: `api-error-403-${error.code ?? detail}`,
          content: detail,
        });
      },
      onNotFound: (error) => {
        const detail = error.localizedMessage || translate('errors.notFoundDefault');
        message.error({
          key: `api-error-404-${error.code ?? detail}`,
          content: detail,
        });
      },
      onConflict: (error) => {
        if (error.code === 'MODULE_DRAINING') {
          message.warning({
            key: 'api-error-module-draining',
            content: translate('errors.moduleDrainingToast'),
          });
          void refreshUser();
          return;
        }
        const traceText = error.traceId ? translate('errors.traceParen', { traceId: error.traceId }) : '';
        message.warning({
          key: `api-error-409-${error.code ?? 'conflict'}`,
          content: `${error.localizedMessage || translate('errors.conflictDefault')}${traceText}`,
        });
      },
      onRateLimited: (error) => {
        const wait = error.retryAfterSeconds
          ? translate('auth.waitSeconds', { seconds: error.retryAfterSeconds })
          : translate('auth.waitLater');
        message.warning({
          key: 'api-error-429',
          content: translate('errors.rateLimited', { wait }),
        });
      },
      onServerError: (error) => {
        if (error.status === 503 && error.code === 'SERVICE_IN_MAINTENANCE') {
          void queryClient.invalidateQueries({ queryKey: brandKeys.public });
          if (window.location.pathname !== '/maintenance' && window.location.pathname !== '/login') {
            navigate('/maintenance', {
              replace: true,
              state: { detail: error.problem?.detail },
            });
          }
          return;
        }
        const codeText = error.code ? `[${error.code}] ` : '';
        const traceText = error.traceId ? translate('errors.traceParen', { traceId: error.traceId }) : '';
        message.error({
          key: `api-error-5xx-${error.traceId ?? error.code ?? error.status}`,
          content: `${codeText}${error.localizedMessage || translate('errors.serverErrorDefault')}${traceText}`,
        });
      },
      onNetworkError: (error) => {
        message.error({
          key: 'api-error-network',
          content: error.message || translate('errors.networkError'),
        });
      },
    });
  }, [clearSessionState, message, navigate, queryClient, refreshUser]);

  const login = useCallback(
    async (input: LoginInput): Promise<CurrentUser> => {
      setSessionGeneration((g) => g + 1);
      await queryClient.cancelQueries({
        predicate: (query) => !isBrandQueryKey(query.queryKey),
      });
      clearScopedSessionCache();
      const me = await authApi.login(input);
      unauthorizedHandledRef.current = false;
      setSuppressReturnPath(false);
      bindUser(me.id);
      queryClient.setQueryData<CurrentUser | null>(authKeys.me, me);
      return me;
    },
    [bindUser, clearScopedSessionCache, queryClient],
  );

  const handleSessionRevoked = useCallback(() => {
    if (unauthorizedHandledRef.current) return;
    unauthorizedHandledRef.current = true;
    setSuppressReturnPath(true);
    clearSessionState();
    message.warning({
      key: 'api-error-session-revoked',
      content: translate('auth.sessionForceRevoked'),
    });
    navigate('/login', { replace: true, state: null });
  }, [clearSessionState, message, navigate]);

  const logout = useCallback(async () => {
    try {
      await authApi.logout();
    } finally {
      unauthorizedHandledRef.current = true;
      setSuppressReturnPath(true);
      setSessionGeneration((g) => g + 1);
      await queryClient.cancelQueries({
        predicate: (query) => !isBrandQueryKey(query.queryKey),
      });
      bindUser(null);
      clearCsrfToken();
      clearScopedSessionCache();
      queryClient.setQueryData<CurrentUser | null>(authKeys.me, null);
      navigate('/login', { replace: true, state: null });
    }
  }, [bindUser, clearScopedSessionCache, navigate, queryClient]);

  const permissions = useMemo(() => new Set(user?.permissions ?? []), [user?.permissions]);
  const buttonCodes = useMemo(() => new Set(user?.buttonCodes ?? []), [user?.buttonCodes]);
  const menus = useMemo(() => user?.menus ?? [], [user?.menus]);
  const accessibleRoutes = useMemo(() => user?.accessibleRoutes ?? [], [user?.accessibleRoutes]);
  const hasExplicitEnabledModules = Array.isArray(user?.enabledModules);
  const enabledModules = useMemo<ReadonlySet<string>>(
    () => new Set(user?.enabledModules ?? []),
    [user?.enabledModules],
  );
  const moduleStates = useMemo<Readonly<Record<string, string>>>(
    () => user?.moduleStates ?? {},
    [user?.moduleStates],
  );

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

  const isModuleEnabled = useCallback(
    (moduleKey?: string | null) => {
      if (!moduleKey) return true;
      if (!hasExplicitEnabledModules) {
        const state = moduleStates[moduleKey];
        return state === undefined || state === 'Enabled' || state === 'Draining' || state === 'PendingRestart';
      }
      return enabledModules.has(moduleKey);
    },
    [enabledModules, hasExplicitEnabledModules, moduleStates],
  );

  const getModuleState = useCallback(
    (moduleKey: string) => moduleStates[moduleKey],
    [moduleStates],
  );

  const value = useMemo<AuthContextValue>(
    () => ({
      status,
      user,
      authError,
      isRetryingAuth: meQuery.isFetching,
      suppressReturnPath,
      sessionGeneration,
      permissions,
      buttonCodes,
      menus,
      accessibleRoutes,
      enabledModules,
      moduleStates,
      hasPermission,
      hasAnyPermission,
      hasButton,
      hasAnyButton,
      hasMenuPath,
      isModuleEnabled,
      getModuleState,
      login,
      logout,
      handleSessionRevoked,
      refreshUser,
      retryAuth,
    }),
    [
      status,
      user,
      authError,
      meQuery.isFetching,
      suppressReturnPath,
      sessionGeneration,
      permissions,
      buttonCodes,
      menus,
      accessibleRoutes,
      enabledModules,
      moduleStates,
      hasPermission,
      hasAnyPermission,
      hasButton,
      hasAnyButton,
      hasMenuPath,
      isModuleEnabled,
      getModuleState,
      login,
      logout,
      handleSessionRevoked,
      refreshUser,
      retryAuth,
    ],
  );

  const accessValue = useMemo<AuthAccessContextValue>(
    () => ({
      permissions,
      buttonCodes,
      menus,
      accessibleRoutes,
      enabledModules,
      moduleStates,
      hasPermission,
      hasAnyPermission,
      hasButton,
      hasAnyButton,
      hasMenuPath,
      isModuleEnabled,
      getModuleState,
    }),
    [
      permissions,
      buttonCodes,
      menus,
      accessibleRoutes,
      enabledModules,
      moduleStates,
      hasPermission,
      hasAnyPermission,
      hasButton,
      hasAnyButton,
      hasMenuPath,
      isModuleEnabled,
      getModuleState,
    ],
  );

  return (
    <AuthAccessContext.Provider value={accessValue}>
      <AuthContext.Provider value={value}>{children}</AuthContext.Provider>
    </AuthAccessContext.Provider>
  );
};
