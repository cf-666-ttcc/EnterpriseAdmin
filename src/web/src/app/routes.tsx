import React, { Suspense, lazy } from 'react';
import { Alert, App, Button, Card, Descriptions, Result, Space, Spin, Tag, Typography } from 'antd';
import { PageContainer } from '@ant-design/pro-components/layout';
import { Navigate, Route, Routes, useLocation, useNavigate } from 'react-router-dom';
import { ApiError } from '@/api/client';
import { useAuth } from './AuthContext';
import { featureRoutes, findFeatureRoute, isHomeRoute, registeredComponentKeys } from './features';
import { useUserPreferences } from './UserPreferencesContext';
import { NotFoundPage } from './NotFoundPage';
import { LoginPage } from '@/features/auth/LoginPage';
import { MenuRouteGuard } from '@/shared/MenuRouteGuard';
import { findAccessibleRoute, isSafeReturnPath } from '@/shared/navigation';
import { useI18n } from '@/shared/i18n';

// Lazy-load AdminLayout so unauthenticated /login visitors never download dashboard/sidebar chunks
const AdminLayout = lazy(() =>
  import('./AdminLayout').then((m) => ({ default: m.AdminLayout })),
);

const PageLoadingFallback: React.FC = () => (
  <div style={{ display: 'flex', justifyContent: 'center', alignItems: 'center', padding: '64px 0' }}>
    <Spin />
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
  const { status, suppressReturnPath } = useAuth();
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
  return <>{children}</>;
};

const DynamicMenuFallback: React.FC = () => {
  const { t, translateMenuTitle } = useI18n();
  const { accessibleRoutes } = useAuth();
  const location = useLocation();
  const matched = findAccessibleRoute(accessibleRoutes, location.pathname);

  if (!matched) {
    return <NotFoundPage />;
  }

  const hasMissingViewBinding =
    Boolean(matched.componentKey) && !registeredComponentKeys.has(matched.componentKey!);

  return (
    <PageContainer title={<h1>{translateMenuTitle(matched.code, matched.title)}</h1>}>
      <Card>
        {hasMissingViewBinding && (
          <Alert
            type="warning"
            showIcon
            style={{ marginBottom: 16 }}
            title={t('shell.missingViewTitle')}
            description={t('shell.missingViewDesc', { key: matched.componentKey })}
          />
        )}
        <Descriptions bordered size="small" column={1}>
          <Descriptions.Item label={t('shell.menuCode')}>
            <Tag color="blue">{matched.code}</Tag>
          </Descriptions.Item>
          <Descriptions.Item label={t('shell.routePath')}>{matched.path}</Descriptions.Item>
          <Descriptions.Item label={t('shell.boundComponent')}>
            {matched.componentKey ? (
              <Tag color={hasMissingViewBinding ? 'warning' : 'default'}>{matched.componentKey}</Tag>
            ) : (
              <Typography.Text type="secondary">{t('shell.unboundComponent')}</Typography.Text>
            )}
          </Descriptions.Item>
        </Descriptions>
        <Typography.Paragraph type="secondary" style={{ marginTop: 16, marginBottom: 0 }}>
          {hasMissingViewBinding ? t('shell.missingViewFooter') : t('shell.dynamicMenuFooter')}
        </Typography.Paragraph>
      </Card>
    </PageContainer>
  );
};

const LoginRedirect: React.FC = () => {
  const { t } = useI18n();
  const { accessibleRoutes, isModuleEnabled } = useAuth();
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

  if (!target && isLoading) return <FullPageLoading />;
  return <Navigate to={target ?? (available && homePath ? homePath : '/')} replace />;
};

export const AppRoutes: React.FC = () => {
  const { status, user } = useAuth();

  return (
    <Suspense fallback={<PageLoadingFallback />}>
      <Routes>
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
