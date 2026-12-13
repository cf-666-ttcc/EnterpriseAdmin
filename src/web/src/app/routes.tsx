import React, { Suspense, lazy } from 'react';
import { Spin, Typography } from 'antd';
import { Navigate, Route, Routes, useLocation } from 'react-router-dom';
import { useAuth } from './AuthContext';
import { ForbiddenPage } from './ForbiddenPage';
import { NotFoundPage } from './NotFoundPage';
import { LoginPage } from '@/features/auth/LoginPage';
import { PermissionGuard } from '@/shared/PermissionGuard';
import { ROUTE_PERMISSIONS } from '@/shared/navigation';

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
          <Route index element={<DashboardPage />} />

          <Route
            path="expenses"
            element={
              <PermissionGuard permission={[...ROUTE_PERMISSIONS.expenses]} fallback={<ForbiddenPage />}>
                <ExpenseListPage />
              </PermissionGuard>
            }
          />
          <Route
            path="expenses/pending"
            element={
              <PermissionGuard permission={[...ROUTE_PERMISSIONS.expensesPending]} fallback={<ForbiddenPage />}>
                <PendingApprovalPage />
              </PermissionGuard>
            }
          />
          <Route
            path="expenses/:id"
            element={
              <PermissionGuard permission={[...ROUTE_PERMISSIONS.expenses]} fallback={<ForbiddenPage />}>
                <ExpenseDetailPage />
              </PermissionGuard>
            }
          />

          <Route path="jobs" element={<JobsPage />} />
          <Route path="notifications" element={<NotificationsPage />} />

          <Route
            path="organization/departments"
            element={
              <PermissionGuard permission={[...ROUTE_PERMISSIONS.departments]} fallback={<ForbiddenPage />}>
                <DepartmentsPage />
              </PermissionGuard>
            }
          />
          <Route
            path="organization/users"
            element={
              <PermissionGuard permission={[...ROUTE_PERMISSIONS.users]} fallback={<ForbiddenPage />}>
                <UsersPage />
              </PermissionGuard>
            }
          />
          <Route
            path="permissions/roles"
            element={
              <PermissionGuard permission={[...ROUTE_PERMISSIONS.roles]} fallback={<ForbiddenPage />}>
                <RolesPage />
              </PermissionGuard>
            }
          />
          <Route
            path="audit"
            element={
              <PermissionGuard permission={[...ROUTE_PERMISSIONS.audit]} fallback={<ForbiddenPage />}>
                <AuditLogPage />
              </PermissionGuard>
            }
          />
          <Route
            path="system/dictionaries"
            element={
              <PermissionGuard permission={[...ROUTE_PERMISSIONS.dictionaries]} fallback={<ForbiddenPage />}>
                <DictionariesPage />
              </PermissionGuard>
            }
          />
          <Route
            path="system/settings"
            element={
              <PermissionGuard permission={[...ROUTE_PERMISSIONS.settings]} fallback={<ForbiddenPage />}>
                <SettingsPage />
              </PermissionGuard>
            }
          />

          <Route path="*" element={<NotFoundPage />} />
        </Route>
      </Routes>
    </Suspense>
  );
};
