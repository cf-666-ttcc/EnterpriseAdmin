import React, { Suspense, lazy } from 'react';
import { Alert, Button, Card, Descriptions, Result, Space, Spin, Tag, Typography } from 'antd';
import { PageContainer } from '@ant-design/pro-components/layout';
import { Navigate, Route, Routes, useLocation, useNavigate } from 'react-router-dom';
import { ApiError } from '@/api/client';
import { useAuth } from './AuthContext';
import { featureRoutes, registeredComponentKeys } from './features';
import { NotFoundPage } from './NotFoundPage';
import { LoginPage } from '@/features/auth/LoginPage';
import { MenuRouteGuard } from '@/shared/MenuRouteGuard';
import { findAccessibleRoute, isSafeReturnPath } from '@/shared/navigation';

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

const AuthErrorPage: React.FC = () => {
  const { authError, isRetryingAuth, retryAuth } = useAuth();
  const navigate = useNavigate();
  const detail = authError?.message || '无法加载当前会话与菜单权限，请检查网络或服务状态后重试。';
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
        title="应用初始化失败"
        subTitle={
          <Space direction="vertical" size={4}>
            <span>{detail}</span>
            {(code || traceId) && (
              <Typography.Text type="secondary" style={{ fontSize: 12 }}>
                {[code ? `错误码：${code}` : null, traceId ? `追踪编号：${traceId}` : null]
                  .filter(Boolean)
                  .join(' · ')}
              </Typography.Text>
            )}
          </Space>
        }
        extra={
          <Space>
            <Button type="primary" loading={isRetryingAuth} onClick={() => void retryAuth()}>
              重试加载
            </Button>
            <Button onClick={() => navigate('/login', { replace: true })}>前往登录页</Button>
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
    const candidate = `${location.pathname}${location.search}`;
    return (
      <Navigate
        to="/login"
        state={!suppressReturnPath && isSafeReturnPath(candidate) ? { from: candidate } : undefined}
        replace
      />
    );
  }
  return <>{children}</>;
};

/**
 * Distinguishes an authorized dynamic DB menu placeholder from an unregistered component binding
 * or an unknown 404 route so a misconfigured DB menu never white-screens the application.
 */
const DynamicMenuFallback: React.FC = () => {
  const { accessibleRoutes } = useAuth();
  const location = useLocation();
  const matched = findAccessibleRoute(accessibleRoutes, location.pathname);

  if (!matched) {
    return <NotFoundPage />;
  }

  const hasMissingViewBinding =
    Boolean(matched.componentKey) && !registeredComponentKeys.has(matched.componentKey!);

  return (
    <PageContainer title={<h1>{matched.title}</h1>}>
      <Card>
        {hasMissingViewBinding && (
          <Alert
            type="warning"
            showIcon
            style={{ marginBottom: 16 }}
            title="菜单绑定的前端视图未注册"
            description={`视图标识「${matched.componentKey}」未在前端路由注册表中登记，请联系管理员核对菜单配置。`}
          />
        )}
        <Descriptions bordered size="small" column={1}>
          <Descriptions.Item label="菜单编码">
            <Tag color="blue">{matched.code}</Tag>
          </Descriptions.Item>
          <Descriptions.Item label="路由路径">{matched.path}</Descriptions.Item>
          <Descriptions.Item label="绑定视图标识">
            {matched.componentKey ? (
              <Tag color={hasMissingViewBinding ? 'warning' : 'default'}>{matched.componentKey}</Tag>
            ) : (
              <Typography.Text type="secondary">未绑定前端组件</Typography.Text>
            )}
          </Descriptions.Item>
        </Descriptions>
        <Typography.Paragraph type="secondary" style={{ marginTop: 16, marginBottom: 0 }}>
          {hasMissingViewBinding
            ? '当前已安全降级为占位页面，您仍可从导航切换至其他已授权功能。'
            : '该路由已通过数据库菜单配置并完成角色授权，当前尚未绑定内置业务视图组件。'}
        </Typography.Paragraph>
      </Card>
    </PageContainer>
  );
};

export const AppRoutes: React.FC = () => {
  const { status } = useAuth();
  const location = useLocation();
  const from = (location.state as { from?: unknown } | null)?.from;
  const loginTarget = typeof from === 'string' && isSafeReturnPath(from) ? from : '/';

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
              <MenuRouteGuard
                path={path}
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
