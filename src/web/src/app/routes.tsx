import React from 'react';
import { Spin, Typography } from 'antd';
import { Navigate, Route, Routes, useLocation } from 'react-router-dom';
import { useAuth } from './AuthContext';
import { AdminLayout } from './AdminLayout';
import { ForbiddenPage } from './ForbiddenPage';
import { NotFoundPage } from './NotFoundPage';
import { LoginPage } from '@/features/auth/LoginPage';
import { DashboardPage } from '@/features/dashboard/DashboardPage';
import { ExpenseListPage } from '@/features/expenses/ExpenseListPage';
import { ExpenseDetailPage } from '@/features/expenses/ExpenseDetailPage';
import { PendingApprovalPage } from '@/features/expenses/PendingApprovalPage';
import { DepartmentsPage } from '@/features/organization/DepartmentsPage';
import { UsersPage } from '@/features/organization/UsersPage';
import { RolesPage } from '@/features/permissions/RolesPage';
import { AuditLogPage } from '@/features/audit/AuditLogPage';
import { JobsPage } from '@/features/jobs/JobsPage';
import { DictionariesPage } from '@/features/system/DictionariesPage';
import { SettingsPage } from '@/features/system/SettingsPage';
import { NotificationsPage } from '@/features/notifications/NotificationsPage';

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

const RequirePermission: React.FC<{ permission: string; children: React.ReactNode }> = ({
  permission,
  children,
}) => {
  const { hasPermission } = useAuth();
  if (!hasPermission(permission)) {
    return <ForbiddenPage />;
  }
  return <>{children}</>;
};

export const AppRoutes: React.FC = () => {
  const { status } = useAuth();

  return (
    <Routes>
      <Route
        path="/login"
        element={status === 'authenticated' ? <Navigate to="/" replace /> : <LoginPage />}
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
            <RequirePermission permission="expenses.read">
              <ExpenseListPage />
            </RequirePermission>
          }
        />
        <Route
          path="expenses/pending"
          element={
            <RequirePermission permission="expenses.approve">
              <PendingApprovalPage />
            </RequirePermission>
          }
        />
        <Route
          path="expenses/:id"
          element={
            <RequirePermission permission="expenses.read">
              <ExpenseDetailPage />
            </RequirePermission>
          }
        />

        <Route path="jobs" element={<JobsPage />} />
        <Route path="notifications" element={<NotificationsPage />} />

        <Route
          path="organization/departments"
          element={
            <RequirePermission permission="departments.manage">
              <DepartmentsPage />
            </RequirePermission>
          }
        />
        <Route
          path="organization/users"
          element={
            <RequirePermission permission="users.manage">
              <UsersPage />
            </RequirePermission>
          }
        />
        <Route
          path="permissions/roles"
          element={
            <RequirePermission permission="roles.manage">
              <RolesPage />
            </RequirePermission>
          }
        />
        <Route
          path="audit"
          element={
            <RequirePermission permission="audit.read">
              <AuditLogPage />
            </RequirePermission>
          }
        />
        <Route
          path="system/dictionaries"
          element={
            <RequirePermission permission="dictionaries.manage">
              <DictionariesPage />
            </RequirePermission>
          }
        />
        <Route
          path="system/settings"
          element={
            <RequirePermission permission="settings.manage">
              <SettingsPage />
            </RequirePermission>
          }
        />

        <Route path="forbidden" element={<ForbiddenPage />} />
        <Route path="*" element={<NotFoundPage />} />
      </Route>
    </Routes>
  );
};
