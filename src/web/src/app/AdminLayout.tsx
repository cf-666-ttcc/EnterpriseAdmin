import React, { useEffect, useMemo, useState } from 'react';
import { Avatar, Button, Dropdown, Space, Typography, type MenuProps } from 'antd';
import {
  DefaultFooter,
  ProLayout,
  SettingDrawer,
  type MenuDataItem,
} from '@ant-design/pro-components/layout';
import { KeyOutlined, LogoutOutlined, UndoOutlined, UserOutlined } from '@ant-design/icons';
import { useQuery } from '@tanstack/react-query';
import { Link, Outlet, useLocation } from 'react-router-dom';
import { useAuth } from './AuthContext';
import { useLayoutSettings } from './LayoutSettingsContext';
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

function findFirstLeafNodePath(node: UserMenuNodeDto): string | undefined {
  if (isSafeInternalPath(node.path)) {
    return node.path;
  }
  for (const child of node.children) {
    const found = findFirstLeafNodePath(child);
    if (found) return found;
  }
  return undefined;
}

function buildDirectoryFirstPaths(nodes: readonly UserMenuNodeDto[]): Map<string, string> {
  const map = new Map<string, string>();
  const visit = (items: readonly UserMenuNodeDto[]) => {
    for (const node of items) {
      if (!isSafeInternalPath(node.path) && node.children.length > 0) {
        const firstPath = findFirstLeafNodePath(node);
        if (firstPath) {
          map.set(node.code, firstPath);
        }
      }
      if (node.children.length > 0) {
        visit(node.children);
      }
    }
  };
  visit(nodes);
  return map;
}

export const AdminLayout: React.FC = () => {
  const [changePwdOpen, setChangePwdOpen] = useState(false);
  const [settingOpen, setSettingOpen] = useState(false);
  const { user, menus, accessibleRoutes, logout } = useAuth();
  const { settings, updateSettings, resetSettings } = useLayoutSettings();
  const location = useLocation();
  const route = useMemo(() => ({ children: toMenuData(menus) }), [menus]);
  const directoryFirstPaths = useMemo(() => buildDirectoryFirstPaths(menus), [menus]);
  const { selectedKeys, openKeys } = resolveMenuSelection(menus, location.pathname);

  useEffect(() => {
    if (!settingOpen) return;
    const onKeyDown = (event: KeyboardEvent) => {
      if (event.key !== 'Escape' || event.isComposing) return;
      if (document.querySelector('.ant-pro-setting-drawer-list .ant-select-open')) {
        return;
      }
      setSettingOpen(false);
    };
    window.addEventListener('keydown', onKeyDown);
    return () => window.removeEventListener('keydown', onKeyDown);
  }, [settingOpen]);

  // In splitMenus mode, ProLayout reads selectedKeys[0] to pick the top-level branch for the left sider.
  const effectiveSelectedKeys = useMemo(() => {
    if (settings.layout === 'mix' && settings.splitMenus && openKeys.length > 0) {
      return [...openKeys, ...selectedKeys];
    }
    return selectedKeys;
  }, [openKeys, selectedKeys, settings.layout, settings.splitMenus]);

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
      layout={settings.layout}
      navTheme={settings.navTheme}
      colorPrimary={settings.colorPrimary}
      contentWidth={settings.contentWidth}
      fixedHeader={settings.fixedHeader}
      fixSiderbar={settings.fixSiderbar}
      siderMenuType={settings.siderMenuType}
      splitMenus={settings.splitMenus}
      headerTitleRender={settings.menuHeaderRender === false ? false : undefined}
      menuHeaderRender={settings.menuHeaderRender}
      footerRender={
        settings.footerRender === false
          ? false
          : () => <DefaultFooter copyright={`${new Date().getFullYear()} ${siteName}`} links={false} />
      }
      siderWidth={224}
      route={route}
      location={location}
      menu={{ locale: false, autoClose: false }}
      selectedKeys={effectiveSelectedKeys}
      menuProps={{ defaultOpenKeys: openKeys }}
      menuItemRender={(item, dom) => {
        const dirTarget =
          settings.layout === 'mix' && settings.splitMenus && item.key
            ? directoryFirstPaths.get(item.key)
            : undefined;
        const targetPath = dirTarget ?? (isSafeInternalPath(item.path) ? item.path : undefined);
        return targetPath ? (
          <Link to={targetPath} onClick={item.isMobile ? item.onClick : undefined}>
            {dom}
          </Link>
        ) : (
          dom
        );
      }}
      breadcrumbRender={() => breadcrumbItems}
      itemRender={(item) => item.title}
      pageTitleRender={() => siteName}
      actionsRender={(layoutProps) => {
        const hideAccountName = Boolean(layoutProps.collapsed && settings.layout === 'side');
        return [
          <NotificationsPopover key="notifications" />,
          <Dropdown key="account" menu={{ items: userMenuItems }} placement="bottomRight" trigger={['click']}>
            <Button type="text" aria-label="账户菜单" className="account-menu">
              <Space>
                <Avatar size="small" icon={<UserOutlined />} />
                {!hideAccountName && (
                  <span className="account-name">{user?.displayName || user?.userName}</span>
                )}
              </Space>
            </Button>
          </Dropdown>,
        ];
      }}
    >
      <Outlet />
      <ChangePasswordModal open={changePwdOpen} onClose={() => setChangePwdOpen(false)} />
      <SettingDrawer
        key={user?.id ?? 'anon'}
        pathname={location.pathname}
        collapse={settingOpen}
        onCollapseChange={setSettingOpen}
        enableDarkTheme
        disableUrlParams
        hideHintAlert
        hideCopyButton
        settings={settings}
        onSettingChange={updateSettings}
        drawerProps={{
          title: '布局与主题设置',
          styles: { body: { overflowY: 'auto' } },
          footer: (
            <Button block icon={<UndoOutlined />} onClick={resetSettings}>
              恢复默认
            </Button>
          ),
        }}
      />
    </ProLayout>
  );
};
