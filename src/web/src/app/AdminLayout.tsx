import React, { useEffect, useMemo, useState } from 'react';
import {
  Avatar,
  Breadcrumb,
  Button,
  Dropdown,
  Layout,
  Menu,
  Space,
  Typography,
  theme,
} from 'antd';
import type { MenuProps } from 'antd';
import {
  KeyOutlined,
  LogoutOutlined,
  MenuFoldOutlined,
  MenuUnfoldOutlined,
  UserOutlined,
} from '@ant-design/icons';
import { useQuery } from '@tanstack/react-query';
import { Link, Outlet, useLocation, useNavigate } from 'react-router-dom';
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

const { Header, Sider, Content } = Layout;

function toAntdMenuItems(nodes: readonly UserMenuNodeDto[]): NonNullable<MenuProps['items']> {
  return nodes.map((node) => {
    const key = node.path ? (node.path === '/' ? '/' : node.path.replace(/\/$/, '')) : node.code;
    const icon = renderMenuIcon(node.icon);
    if (node.children.length > 0) {
      return {
        key,
        icon,
        label: node.title,
        children: toAntdMenuItems(node.children),
      };
    }
    return {
      key,
      icon,
      label: node.title,
    };
  });
}

export const AdminLayout: React.FC = () => {
  const [collapsed, setCollapsed] = useState(false);
  const [changePwdOpen, setChangePwdOpen] = useState(false);
  const { user, menus, accessibleRoutes, logout } = useAuth();
  const location = useLocation();
  const navigate = useNavigate();
  const {
    token: { colorBgContainer, borderRadiusLG },
  } = theme.useToken();

  const settingsQuery = useQuery({
    queryKey: settingsKeys.all,
    queryFn: ({ signal }) => systemApi.getSettings(signal),
    staleTime: 5 * 60_000,
  });

  const siteName = useMemo(
    () => settingsQuery.data?.find((s) => s.key === 'SiteName')?.value || '企业后台管理',
    [settingsQuery.data],
  );

  useEffect(() => {
    document.title = siteName;
  }, [siteName]);

  const antdMenuItems = useMemo<MenuProps['items']>(() => toAntdMenuItems(menus), [menus]);

  const { selectedKeys, openKeys: routeOpenKeys } = useMemo(
    () => resolveMenuSelection(menus, location.pathname),
    [menus, location.pathname],
  );

  const routeOpenKeySig = `${location.pathname}::${routeOpenKeys.join('|')}`;
  const [manualOpenKeys, setManualOpenKeys] = useState<string[]>(() => routeOpenKeys);
  const [prevOpenSig, setPrevOpenSig] = useState(routeOpenKeySig);
  if (prevOpenSig !== routeOpenKeySig) {
    setPrevOpenSig(routeOpenKeySig);
    if (routeOpenKeys.length > 0) {
      const merged = Array.from(new Set([...manualOpenKeys, ...routeOpenKeys]));
      if (merged.length !== manualOpenKeys.length) {
        setManualOpenKeys(merged);
      }
    }
  }

  const effectiveOpenKeys = collapsed ? [] : manualOpenKeys;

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
    <Layout style={{ minHeight: '100vh' }}>
      <Sider
        collapsible
        collapsed={collapsed}
        onCollapse={setCollapsed}
        breakpoint="lg"
        collapsedWidth={64}
        width={220}
        trigger={null}
        style={{
          overflow: 'auto',
          height: '100vh',
          position: 'sticky',
          top: 0,
          left: 0,
        }}
      >
        <div
          title={siteName}
          style={{
            height: 56,
            display: 'flex',
            alignItems: 'center',
            justifyContent: collapsed ? 'center' : 'flex-start',
            padding: collapsed ? '0 8px' : '0 20px',
            color: '#fff',
            fontWeight: 600,
            fontSize: 16,
            whiteSpace: 'nowrap',
            overflow: 'hidden',
            textOverflow: 'ellipsis',
            borderBottom: '1px solid rgba(255,255,255,0.1)',
          }}
        >
          {collapsed ? 'EA' : siteName}
        </div>
        <Menu
          theme="dark"
          mode="inline"
          selectedKeys={selectedKeys}
          openKeys={effectiveOpenKeys}
          onOpenChange={(keys) => setManualOpenKeys(keys)}
          items={antdMenuItems}
          onClick={({ key }) => {
            if (isSafeInternalPath(key)) {
              navigate(key);
            }
          }}
        />
      </Sider>

      <Layout>
        <Header
          style={{
            padding: '0 20px',
            background: colorBgContainer,
            display: 'flex',
            alignItems: 'center',
            justifyContent: 'space-between',
            borderBottom: '1px solid #f0f0f0',
            position: 'sticky',
            top: 0,
            zIndex: 10,
            height: 56,
          }}
        >
          <Space size="middle">
            <Button
              type="text"
              aria-label={collapsed ? '展开侧边栏' : '收起侧边栏'}
              icon={collapsed ? <MenuUnfoldOutlined /> : <MenuFoldOutlined />}
              onClick={() => setCollapsed((prev) => !prev)}
            />
            <Breadcrumb items={breadcrumbItems} />
          </Space>

          <Space size="small">
            <NotificationsPopover />
            <Dropdown menu={{ items: userMenuItems }} placement="bottomRight" trigger={['click']}>
              <Button type="text" style={{ height: 40, padding: '0 8px' }}>
                <Space>
                  <Avatar size="small" icon={<UserOutlined />} />
                  <span>{user?.displayName || user?.userName}</span>
                </Space>
              </Button>
            </Dropdown>
          </Space>
        </Header>

        <Content
          style={{
            margin: '16px',
            padding: '20px',
            background: colorBgContainer,
            borderRadius: borderRadiusLG,
            minHeight: 'calc(100vh - 88px)',
          }}
        >
          <Outlet />
        </Content>
      </Layout>

      <ChangePasswordModal open={changePwdOpen} onClose={() => setChangePwdOpen(false)} />
    </Layout>
  );
};
