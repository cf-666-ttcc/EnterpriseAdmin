import React, { Suspense } from 'react';
import { Alert, Avatar, Col, Row, Skeleton, Space, Tag, Typography } from 'antd';
import { PageContainer } from '@ant-design/pro-components/layout';
import { ProCard } from '@ant-design/pro-components/card';
import {
  ArrowRightOutlined,
  BellOutlined,
  ScheduleOutlined,
  UserOutlined,
} from '@ant-design/icons';
import { Link } from 'react-router-dom';
import { useAuth } from '@/app/AuthContext';
import { ErrorBoundary } from '@/app/ErrorBoundary';
import { dashboardShortcuts, dashboardWidgets } from '@/app/features';
import { isSafeInternalPath } from '@/shared/navigation';
import { renderMenuIcon } from '@/shared/iconRegistry';

export const DashboardPage: React.FC = () => {
  const { user, hasPermission, accessibleRoutes, hasMenuPath, menus } = useAuth();

  const moduleShortcuts = dashboardShortcuts
    .filter(({ permissionCode, path }) => {
      const permitted = !permissionCode || hasPermission(permissionCode);
      const routeAllowed = !accessibleRoutes.length || hasMenuPath(path);
      return permitted && routeAllowed;
    })
    .map(({ path, name, iconKey }) => ({
      path,
      name,
      icon: renderMenuIcon(iconKey),
    }));

  const coreShortcuts = [
    { path: '/profile', name: '个人中心', icon: <UserOutlined /> },
    { path: '/jobs', name: '任务中心', icon: <ScheduleOutlined /> },
    { path: '/notifications', name: '站内通知', icon: <BellOutlined /> },
  ].filter(({ path }) => !accessibleRoutes.length || hasMenuPath(path));

  const shortcuts = [...moduleShortcuts, ...coreShortcuts];
  const authorizedGroups = menus.filter((group) => group.children.length > 0);
  const topLevelAuthorizedLinks = menus.filter(
    (item) => item.children.length === 0 && isSafeInternalPath(item.path) && item.path !== '/',
  );
  const userInitial = (user?.displayName || user?.userName || 'U').slice(0, 1).toUpperCase();

  return (
    <PageContainer
      title={<h1>欢迎回来，{user?.displayName || user?.userName}</h1>}
      content={
        <Space size={8} wrap>
          <Avatar size="small" src={user?.avatarUrl ?? undefined}>
            {userInitial}
          </Avatar>
          <span>{user?.departmentName || '未分配部门'}</span>
          {(user?.roles ?? []).map((role) => (
            <Tag key={role} color="blue">
              {role}
            </Tag>
          ))}
        </Space>
      }
    >
      <Row gutter={[24, 16]}>
        <Col xs={24} lg={shortcuts.length ? 16 : 24}>
          <div className="page-stack">
            {dashboardWidgets.map((Widget, index) => (
              <ErrorBoundary key={`widget-${index}`}>
                <Suspense
                  fallback={
                    <ProCard>
                      <Skeleton active />
                    </ProCard>
                  }
                >
                  <Widget />
                </Suspense>
              </ErrorBoundary>
            ))}

            <ProCard title="已授权功能入口">
              {authorizedGroups.map((group) => (
                <div key={group.code} className="dashboard-group">
                  <Typography.Text strong>
                    {renderMenuIcon(group.icon)} {group.title}
                  </Typography.Text>
                  {group.children.map(
                    (item) =>
                      isSafeInternalPath(item.path) && (
                        <Link key={item.code} to={item.path}>
                          {item.title}
                        </Link>
                      ),
                  )}
                </div>
              ))}

              {topLevelAuthorizedLinks.length > 0 && (
                <div className="dashboard-group">
                  <Typography.Text strong>常用页面</Typography.Text>
                  {topLevelAuthorizedLinks.map(
                    (item) =>
                      isSafeInternalPath(item.path) && (
                        <Link key={item.code} to={item.path}>
                          {item.title}
                        </Link>
                      ),
                  )}
                </div>
              )}

              {authorizedGroups.length === 0 && topLevelAuthorizedLinks.length === 0 && (
                <Alert
                  showIcon
                  type="info"
                  title="当前账号已登录基础工作台，可通过右侧快捷入口管理个人资料、偏好、任务和通知"
                />
              )}
            </ProCard>
          </div>
        </Col>

        {shortcuts.length > 0 && (
          <Col xs={24} lg={8}>
            <ProCard title="快捷入口">
              {shortcuts.map(({ path, name, icon }) => (
                <Link key={path} className="dashboard-link" to={path}>
                  {icon}
                  <span>{name}</span>
                  <ArrowRightOutlined />
                </Link>
              ))}
            </ProCard>
          </Col>
        )}
      </Row>
    </PageContainer>
  );
};
