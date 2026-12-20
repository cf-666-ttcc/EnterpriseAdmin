import React, { Suspense, lazy } from 'react';
import { App, Button, Result, Skeleton, Space, Spin, Typography } from 'antd';
import { Navigate, Route, Routes, useLocation, useNavigate } from 'react-router-dom';
import { ApiError } from '@/api/client';
import { useAuth } from '../providers/AuthContext';
import { useSiteBrand } from '../providers/BrandContext';
import { featureRoutes, findFeatureRoute, isHomeRoute } from './features';
import { useUserPreferences } from '../providers/UserPreferencesContext';
import { MenuRouteGuard } from '@/shared/guards/MenuRouteGuard';
import { isSafeReturnPath } from '@/shared/utils/navigation';
import { useI18n } from '@/shared/i18n';

// Lazy-load shell, login, and fallback pages so initial entry stays free of @ant-design/pro-components
const AdminLayout = lazy(() =>
  import('../layout/AdminLayout').then((m) => ({ default: m.AdminLayout })),
);
const LoginPage = lazy(() =>
  import('@/features/auth/pages/LoginPage').then((m) => ({ default: m.LoginPage })),
);
const ForceChangePasswordPage = lazy(() =>
  import('@/features/auth/pages/ForceChangePasswordPage').then((m) => ({ default: m.ForceChangePasswordPage })),
);
const MaintenancePage = lazy(() =>
  import('../pages/MaintenancePage').then((m) => ({ default: m.MaintenancePage })),
);
const SetupWizardPage = lazy(() =>
  import('@/features/setup/pages/SetupWizardPage').then((m) => ({ default: m.SetupWizardPage })),
);
const DynamicMenuFallback = lazy(() =>
  import('../pages/DynamicMenuFallback').then((m) => ({ default: m.DynamicMenuFallback })),
);

const PageLoadingFallback: React.FC = () => (
  <div className="page-stack" aria-busy="true" style={{ padding: 24 }}>
    <Skeleton active title={{ width: '32%' }} paragraph={{ rows: 1 }} />
    <Skeleton active title={false} paragraph={{ rows: 5 }} />
  </div>
);

const FullPageLoading: React.FC = () => {
  const { t } = useI18n();
  return (
    <div
      style={{
        display: 'flex',
        flexDirection: 'column',
        justifyContent: 'center',
        alignItems: 'center',
        gap: 12,
        minHeight: '100vh',
      }}
    >
      <Spin size="large" />
      <Typography.Text type="secondary">{t('shell.loadingApp')}</Typography.Text>
    </div>
  );
};

const AuthErrorPage: React.FC = () => {
  const { t } = useI18n();
  const { authError, isRetryingAuth, retryAuth } = useAuth();
  const navigate = useNavigate();
  const detail = authError?.message || t('shell.initFailedDesc');
  const traceId = authError instanceof ApiError ? authError.traceId : undefined;
  const code = authError instanceof ApiError ? authError.code : undefined;

  return (
    <div
      style={{
        display: 'flex',
        justifyContent: 'center',
        alignItems: 'center',
        minHeight: '100vh',
        padding: 24,
      }}
    >
      <Result
        status="error"
        title={t('shell.initFailedTitle')}
        subTitle={
          <Space orientation="vertical" size={4}>
            <span>{detail}</span>
            {(code || traceId) && (
              <Typography.Text type="secondary" style={{ fontSize: 12 }}>
                {[
                  code ? t('errors.codeLabel', { code }) : null,
                  traceId ? t('errors.traceLabel', { traceId }) : null,
                ]
                  .filter(Boolean)
                  .join(' · ')}
              </Typography.Text>
            )}
          </Space>
        }
        extra={
          <Space>
            <Button type="primary" loading={isRetryingAuth} onClick={() => void retryAuth()}>
              {t('shell.retryLoad')}
            </Button>
            <Button onClick={() => navigate('/login', { replace: true })}>{t('shell.goLogin')}</Button>
          </Space>
        }
      />
    </div>
  );
};

const RequireAuth: React.FC<{ children: React.ReactNode }> = ({ children }) => {
  const { status, user, suppressReturnPath } = useAuth();
  const location = useLocation();

  if (status === 'loading') {
    return <FullPageLoading />;
  }
  if (status === 'error') {
    return <AuthErrorPage />;
  }
  if (status === 'unauthenticated') {
    const candidate = `${location.pathname}${location.search}${location.hash}`;
    return (
      <Navigate
        to="/login"
        state={!suppressReturnPath && candidate !== '/' && isSafeReturnPath(candidate) ? { from: candidate } : undefined}
        replace
      />
    );
  }
  if (user?.mustChangePassword) {
    return <Navigate to="/force-change-password" replace />;
  }
  return <>{children}</>;
};

const LoginRedirect: React.FC = () => {
  const { t } = useI18n();
  const { user, accessibleRoutes, isModuleEnabled } = useAuth();
  const { preferences, isLoading } = useUserPreferences();
  const { message } = App.useApp();
  const location = useLocation();
  const from = (location.state as { from?: unknown } | null)?.from;
  const target = typeof from === 'string' && isSafeReturnPath(from) ? from : undefined;
  const home = preferences?.home.effective.defaultHomePath;
  const homePath = typeof home === 'string' ? home : undefined;
  const homeFeature = homePath ? findFeatureRoute(homePath) : undefined;
  const moduleDisabled = Boolean(homeFeature?.meta?.moduleKey && !isModuleEnabled(homeFeature.meta.moduleKey));
  const available = Boolean(
    homePath &&
      !moduleDisabled &&
      accessibleRoutes.some((r) => r.path === homePath && isHomeRoute(r)),
  );
  const unavailable = !target && !isLoading && homePath !== undefined && homePath !== '/' && !available;

  React.useEffect(() => {
    if (unavailable) {
      void message.warning({
        key: 'home-unavailable',
        content: moduleDisabled ? t('shell.homeModuleDisabled') : t('shell.homeUnavailable'),
      });
    }
  }, [message, moduleDisabled, t, unavailable]);

  if (user?.mustChangePassword) return <Navigate to="/force-change-password" replace />;
  if (!target && isLoading) return <FullPageLoading />;
  return <Navigate to={target ?? (available && homePath ? homePath : '/')} replace />;
};

export const AppRoutes: React.FC = () => {
  const { status, user } = useAuth();
  const { setupStatus, setupStatusLoaded } = useSiteBrand();
  const location = useLocation();

  const shouldRedirectToSetup =
    Boolean(setupStatus?.requiresSetup && setupStatus.setupWizardEnabled) &&
    location.pathname !== '/setup';

  if (shouldRedirectToSetup) {
    return <Navigate to="/setup" replace />;
  }

  return (
    <Suspense fallback={<PageLoadingFallback />}>
      <Routes>
        <Route
          path="/setup"
          element={
            !setupStatusLoaded ? (
              <FullPageLoading />
            ) : setupStatus?.requiresSetup && setupStatus.setupWizardEnabled ? (
              <SetupWizardPage />
            ) : (
              <Navigate to={status === 'authenticated' ? '/' : '/login'} replace />
            )
          }
        />

        <Route
          path="/login"
          element={
            status === 'loading' ? (
              <FullPageLoading />
            ) : status === 'error' ? (
              <AuthErrorPage />
            ) : status === 'authenticated' ? (
              <LoginRedirect />
            ) : (
              <LoginPage />
            )
          }
        />

        <Route
          path="/force-change-password"
          element={
            status === 'loading' ? (
              <FullPageLoading />
            ) : status === 'error' ? (
              <AuthErrorPage />
            ) : status === 'unauthenticated' ? (
              <Navigate to="/login" replace />
            ) : !user?.mustChangePassword ? (
              <LoginRedirect />
            ) : (
              <ForceChangePasswordPage />
            )
          }
        />

        <Route path="/maintenance" element={<MaintenancePage />} />

        <Route
          path="/"
          element={
            <RequireAuth>
              {/* Force full shell remount per account ID for strict A->B->A isolation */}
              <AdminLayout key={user?.id ?? 'anonymous'} />
            </RequireAuth>
          }
        >
          {featureRoutes.map(({ path, permissionCode, meta, Page }) => {
            const element = (
              <MenuRouteGuard
                path={path}
                moduleKey={meta?.moduleKey}
                fallbackPermissions={permissionCode ? [permissionCode] : undefined}
              >
                <Page />
              </MenuRouteGuard>
            );
            return path === '/' ? (
              <Route key={path} index element={element} />
            ) : (
              <Route key={path} path={path} element={element} />
            );
          })}
          <Route path="*" element={<DynamicMenuFallback />} />
        </Route>
      </Routes>
    </Suspense>
  );
};
