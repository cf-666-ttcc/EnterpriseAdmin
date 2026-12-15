import React, { Suspense, lazy } from 'react';
import { Card, Descriptions, Spin, Tag, Typography } from 'antd';
import { Navigate, Route, Routes, useLocation } from 'react-router-dom';
import { useAuth } from './AuthContext';
import { featureRoutes } from './features';
import { NotFoundPage } from './NotFoundPage';
import { LoginPage } from '@/features/auth/LoginPage';
import { MenuRouteGuard } from '@/shared/MenuRouteGuard';
import { findAccessibleRoute, isSafeInternalPath } from '@/shared/navigation';

// Lazy-load AdminLayout so unauthenticated /login visitors never download dashboard/sidebar chunks
const AdminLayout = lazy(() =>
  import('./AdminLayout').then((m) => ({ default: m.AdminLayout })),
);

const PageLoadingFallback: React.FC = () => (
  <div style={{ display: 'flex', justifyContent: 'center', alignItems: 'center', padding: '64px 0' }}>
    <Spin />
  </div>
);

const FullPageLoading: React.FC = () => (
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
    <Typography.Text type="secondary">正在加载应用...</Typography.Text>
  </div>
);

const RequireAuth: React.FC<{ children: React.ReactNode }> = ({ children }) => {
  const { status } = useAuth();
  const location = useLocation();

  if (status === 'loading') {
    return <FullPageLoading />;
  }
  if (status === 'unauthenticated') {
    return <Navigate to="/login" state={{ from: location.pathname + location.search }} replace />;
  }
  return <>{children}</>;
};

/**
 * Renders a safe informational placeholder when an administrator configures a new custom
 * menu route in the database before a dedicated frontend view component is registered.
 */
const DynamicMenuFallback: React.FC = () => {
  const { accessibleRoutes } = useAuth();
  const location = useLocation();
  const matched = findAccessibleRoute(accessibleRoutes, location.pathname);

  if (!matched) {
    return <NotFoundPage />;
  }

  return (
    <Card title={matched.title}>
      <Descriptions bordered size="small" column={1}>
        <Descriptions.Item label="菜单编码">
          <Tag color="blue">{matched.code}</Tag>
        </Descriptions.Item>
        <Descriptions.Item label="路由路径">{matched.path}</Descriptions.Item>
        <Descriptions.Item label="绑定视图标识">
          {matched.componentKey || <Typography.Text type="secondary">未绑定前端组件</Typography.Text>}
        </Descriptions.Item>
      </Descriptions>
      <Typography.Paragraph type="secondary" style={{ marginTop: 16, marginBottom: 0 }}>
        该路由已通过数据库菜单配置并完成角色授权，当前尚未绑定内置业务视图组件。
      </Typography.Paragraph>
    </Card>
  );
};

export const AppRoutes: React.FC = () => {
  const { status } = useAuth();
  const location = useLocation();
  const from = (location.state as { from?: unknown } | null)?.from;
  const loginTarget =
    typeof from === 'string' && isSafeInternalPath(from) && from !== '/login' ? from : '/';

  return (
    <Suspense fallback={<PageLoadingFallback />}>
      <Routes>
        <Route
          path="/login"
          element={
            status === 'loading' ? (
              <FullPageLoading />
            ) : status === 'authenticated' ? (
              <Navigate to={loginTarget} replace />
            ) : (
              <LoginPage />
            )
          }
        />

        <Route
          path="/"
          element={
            <RequireAuth>
              <AdminLayout />
            </RequireAuth>
          }
        >
          {featureRoutes.map(({ path, permissionCode, Page }) => {
            const element = (
              <MenuRouteGuard path={path} fallbackPermissions={permissionCode ? [permissionCode] : undefined}>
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
