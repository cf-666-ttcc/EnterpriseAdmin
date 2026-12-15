import React, { useMemo, useState } from 'react';
import { Avatar, Button, Dropdown, Space, Typography, type MenuProps } from 'antd';
import { ProLayout, type MenuDataItem } from '@ant-design/pro-components/layout';
import { KeyOutlined, LogoutOutlined, UserOutlined } from '@ant-design/icons';
import { useQuery } from '@tanstack/react-query';
import { Link, Outlet, useLocation } from 'react-router-dom';
import { useAuth } from './AuthContext';
import { systemApi } from '@/features/system/api';
import type { UserMenuNodeDto } from '@/api/types';
import { ChangePasswordModal } from '@/features/auth/ChangePasswordModal';
import { NotificationsPopover } from '@/features/notifications/NotificationsPopover';
import { renderMenuIcon } from '@/shared/iconRegistry';
import {
  buildBreadcrumbTrail,
  isSafeInternalPath,
  resolveMenuSelection,
} from '@/shared/navigation';
import { settingsKeys } from '@/features/system/queryKeys';

function toMenuData(nodes: readonly UserMenuNodeDto[]): MenuDataItem[] {
  return nodes.map((node) => ({
    key: node.path && node.path !== '/' ? node.path.replace(/\/$/, '') : node.path || node.code,
    path: isSafeInternalPath(node.path) ? node.path : undefined,
    name: node.title,
    icon: renderMenuIcon(node.icon),
    children: node.children.length ? toMenuData(node.children) : undefined,
  }));
}

export const AdminLayout: React.FC = () => {
  const [changePwdOpen, setChangePwdOpen] = useState(false);
  const { user, menus, accessibleRoutes, logout } = useAuth();
  const location = useLocation();
  const route = useMemo(() => ({ children: toMenuData(menus) }), [menus]);
  const { selectedKeys, openKeys } = resolveMenuSelection(menus, location.pathname);

  const settingsQuery = useQuery({
    queryKey: settingsKeys.all,
    queryFn: ({ signal }) => systemApi.getSettings(signal),
    staleTime: 5 * 60_000,
  });

  const siteName = useMemo(
    () => settingsQuery.data?.find((s) => s.key === 'SiteName')?.value || '企业后台管理',
    [settingsQuery.data],
  );

  const breadcrumbItems = useMemo(() => {
    const trail = buildBreadcrumbTrail(accessibleRoutes, location.pathname);
    return trail.map((item, idx) => {
      const isLast = idx === trail.length - 1;
      return {
        title: !isLast && item.path ? <Link to={item.path}>{item.title}</Link> : item.title,
      };
    });
  }, [accessibleRoutes, location.pathname]);

  const userMenuItems = useMemo<MenuProps['items']>(
    () => [
      {
        key: 'profile',
        disabled: true,
        label: (
          <div style={{ padding: '4px 0' }}>
            <div style={{ fontWeight: 600 }}>{user?.displayName || user?.userName}</div>
            <Typography.Text type="secondary" style={{ fontSize: 12 }}>
              {user?.departmentName ? `${user.departmentName} · ` : ''}
              {user?.roles.join(', ') || '普通用户'}
            </Typography.Text>
          </div>
        ),
      },
      { type: 'divider' },
      {
        key: 'change-password',
        icon: <KeyOutlined />,
        label: '修改密码',
        onClick: () => setChangePwdOpen(true),
      },
      {
        key: 'logout',
        icon: <LogoutOutlined />,
        label: '退出登录',
        danger: true,
        onClick: () => {
          void logout();
        },
      },
    ],
    [logout, user],
  );

  return (
    <ProLayout
      title={siteName}
      logo="/brand.svg"
      layout="mix"
      navTheme="light"
      contentWidth="Fluid"
      fixSiderbar
      siderWidth={224}
      route={route}
      location={location}
      menu={{ locale: false, autoClose: false }}
      selectedKeys={selectedKeys}
      menuProps={{ defaultOpenKeys: openKeys }}
      menuItemRender={(item, dom) =>
        isSafeInternalPath(item.path) ? (
          <Link to={item.path} onClick={item.isMobile ? item.onClick : undefined}>{dom}</Link>
        ) : dom
      }
      breadcrumbRender={() => breadcrumbItems}
      itemRender={(item) => item.title}
      pageTitleRender={() => siteName}
      actionsRender={() => [
        <NotificationsPopover key="notifications" />,
        <Dropdown key="account" menu={{ items: userMenuItems }} placement="bottomRight" trigger={['click']}>
          <Button type="text" aria-label="账户菜单" className="account-menu">
            <Space>
              <Avatar size="small" icon={<UserOutlined />} />
              <span className="account-name">{user?.displayName || user?.userName}</span>
            </Space>
          </Button>
        </Dropdown>,
      ]}
    >
      <Outlet />
      <ChangePasswordModal open={changePwdOpen} onClose={() => setChangePwdOpen(false)} />
    </ProLayout>
  );
};
