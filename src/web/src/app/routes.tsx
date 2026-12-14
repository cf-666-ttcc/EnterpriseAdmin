import React, { Suspense, lazy } from 'react';
import { Card, Descriptions, Spin, Tag, Typography } from 'antd';
import { Navigate, Route, Routes, useLocation } from 'react-router-dom';
import { useAuth } from './AuthContext';
import { NotFoundPage } from './NotFoundPage';
import { LoginPage } from '@/features/auth/LoginPage';
import { MenuRouteGuard } from '@/shared/MenuRouteGuard';
import { findAccessibleRoute } from '@/shared/navigation';

// Lazy-load AdminLayout so unauthenticated /login visitors never download dashboard/sidebar chunks
const AdminLayout = lazy(() =>
  import('./AdminLayout').then((m) => ({ default: m.AdminLayout })),
);
const DashboardPage = lazy(() =>
  import('@/features/dashboard/DashboardPage').then((m) => ({ default: m.DashboardPage })),
);
const ExpenseListPage = lazy(() =>
  import('@/features/expenses/ExpenseListPage').then((m) => ({ default: m.ExpenseListPage })),
);
const ExpenseDetailPage = lazy(() =>
  import('@/features/expenses/ExpenseDetailPage').then((m) => ({ default: m.ExpenseDetailPage })),
);
const PendingApprovalPage = lazy(() =>
  import('@/features/expenses/PendingApprovalPage').then((m) => ({ default: m.PendingApprovalPage })),
);
const DepartmentsPage = lazy(() =>
  import('@/features/organization/DepartmentsPage').then((m) => ({ default: m.DepartmentsPage })),
);
const UsersPage = lazy(() =>
  import('@/features/organization/UsersPage').then((m) => ({ default: m.UsersPage })),
);
const RolesPage = lazy(() =>
  import('@/features/permissions/RolesPage').then((m) => ({ default: m.RolesPage })),
);
const MenusPage = lazy(() =>
  import('@/features/permissions/MenusPage').then((m) => ({ default: m.MenusPage })),
);
const AuditLogPage = lazy(() =>
  import('@/features/audit/AuditLogPage').then((m) => ({ default: m.AuditLogPage })),
);
const JobsPage = lazy(() =>
  import('@/features/jobs/JobsPage').then((m) => ({ default: m.JobsPage })),
);
const DictionariesPage = lazy(() =>
  import('@/features/system/DictionariesPage').then((m) => ({ default: m.DictionariesPage })),
);
const SettingsPage = lazy(() =>
  import('@/features/system/SettingsPage').then((m) => ({ default: m.SettingsPage })),
);
const NotificationsPage = lazy(() =>
  import('@/features/notifications/NotificationsPage').then((m) => ({ default: m.NotificationsPage })),
);
const AssetListPage = lazy(() =>
  import('@/features/assets/AssetListPage').then((m) => ({ default: m.AssetListPage })),
);

/**
 * Authoritative list of frontend page ComponentKeys bound to delivered routes.
 * Verified in CI against backend ModuleCatalog manifests.
 */
export const REGISTERED_COMPONENT_KEYS = [
  'DashboardPage',
  'ExpenseListPage',
  'ExpenseDetailPage',
  'PendingApprovalPage',
  'DepartmentsPage',
  'UsersPage',
  'RolesPage',
  'MenusPage',
  'AuditLogPage',
  'JobsPage',
  'DictionariesPage',
  'SettingsPage',
  'NotificationsPage',
  'AssetListPage',
] as const;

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

  return (
    <Suspense fallback={<PageLoadingFallback />}>
      <Routes>
        <Route
          path="/login"
          element={
            status === 'loading' ? (
              <FullPageLoading />
            ) : status === 'authenticated' ? (
              <Navigate to="/" replace />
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
          <Route
            index
            element={
              <MenuRouteGuard path="/">
                <DashboardPage />
              </MenuRouteGuard>
            }
          />

          <Route
            path="expenses"
            element={
              <MenuRouteGuard path="/expenses" fallbackPermissions={['expenses.read']}>
                <ExpenseListPage />
              </MenuRouteGuard>
            }
          />
          <Route
            path="expenses/pending"
            element={
              <MenuRouteGuard path="/expenses/pending" fallbackPermissions={['expenses.approve']}>
                <PendingApprovalPage />
              </MenuRouteGuard>
            }
          />
          <Route
            path="expenses/:id"
            element={
              <MenuRouteGuard path="/expenses/:id" fallbackPermissions={['expenses.read']}>
                <ExpenseDetailPage />
              </MenuRouteGuard>
            }
          />

          <Route
            path="jobs"
            element={
              <MenuRouteGuard path="/jobs">
                <JobsPage />
              </MenuRouteGuard>
            }
          />
          <Route
            path="notifications"
            element={
              <MenuRouteGuard path="/notifications">
                <NotificationsPage />
              </MenuRouteGuard>
            }
          />

          <Route
            path="organization/departments"
            element={
              <MenuRouteGuard path="/organization/departments" fallbackPermissions={['departments.read']}>
                <DepartmentsPage />
              </MenuRouteGuard>
            }
          />
          <Route
            path="organization/users"
            element={
              <MenuRouteGuard path="/organization/users" fallbackPermissions={['users.read']}>
                <UsersPage />
              </MenuRouteGuard>
            }
          />
          <Route
            path="permissions/roles"
            element={
              <MenuRouteGuard path="/permissions/roles" fallbackPermissions={['roles.read']}>
                <RolesPage />
              </MenuRouteGuard>
            }
          />
          <Route
            path="permissions/menus"
            element={
              <MenuRouteGuard path="/permissions/menus" fallbackPermissions={['menus.read']}>
                <MenusPage />
              </MenuRouteGuard>
            }
          />
          <Route
            path="audit"
            element={
              <MenuRouteGuard path="/audit" fallbackPermissions={['audit.read']}>
                <AuditLogPage />
              </MenuRouteGuard>
            }
          />
          <Route
            path="assets"
            element={
              <MenuRouteGuard path="/assets" fallbackPermissions={['assets.read']}>
                <AssetListPage />
              </MenuRouteGuard>
            }
          />
          <Route
            path="system/dictionaries"
            element={
              <MenuRouteGuard path="/system/dictionaries" fallbackPermissions={['dictionaries.manage']}>
                <DictionariesPage />
              </MenuRouteGuard>
            }
          />
          <Route
            path="system/settings"
            element={
              <MenuRouteGuard path="/system/settings" fallbackPermissions={['settings.manage']}>
                <SettingsPage />
              </MenuRouteGuard>
            }
          />

          <Route path="*" element={<DynamicMenuFallback />} />
        </Route>
      </Routes>
    </Suspense>
  );
};
