import React, { useEffect, useMemo, useState } from 'react';
import { Avatar, Button, Dropdown, Space, Typography, type MenuProps } from 'antd';
import {
  DefaultFooter,
  ProLayout,
  type MenuDataItem,
} from '@ant-design/pro-components/layout';
import { KeyOutlined, LogoutOutlined, UserOutlined } from '@ant-design/icons';
import { useQuery } from '@tanstack/react-query';
import { Link, Outlet, useLocation, useNavigate } from 'react-router-dom';
import { useAuth } from './AuthContext';
import { ErrorBoundary } from './ErrorBoundary';
import { findFeatureRoute } from './features';
import { useLayoutSettings } from './LayoutSettingsContext';
import { ProSettingDrawer } from './ProSettingDrawer';
import { systemApi } from '@/features/system/api';
import type { UserMenuNodeDto } from '@/api/types';
import { ChangePasswordModal } from '@/features/auth/ChangePasswordModal';
import { NotificationsPopover } from '@/features/notifications/NotificationsPopover';
import { renderMenuIcon } from '@/shared/iconRegistry';
import {
  buildBreadcrumbTrail,
  isSafeInternalPath,
  normalizePath,
  resolveMenuSelection,
  resolvePageTitle,
} from '@/shared/navigation';
import { settingsKeys } from '@/features/system/queryKeys';

function toMenuData(nodes: readonly UserMenuNodeDto[]): MenuDataItem[] {
  if (!Array.isArray(nodes)) return [];
  const result: MenuDataItem[] = [];
  for (const node of nodes) {
    if (!node || typeof node !== 'object' || typeof node.title !== 'string' || !node.title.trim()) {
      continue;
    }
    const safePath = isSafeInternalPath(node.path) ? node.path : undefined;
    const key = safePath ? normalizePath(safePath) : node.code;
    if (!key) continue;
    const children = Array.isArray(node.children) && node.children.length > 0 ? toMenuData(node.children) : undefined;
    result.push({
      key,
      path: safePath,
      name: node.title,
      icon: renderMenuIcon(node.icon),
      children: children && children.length > 0 ? children : undefined,
    });
  }
  return result;
}

function findFirstLeafNodePath(node: UserMenuNodeDto): string | undefined {
  if (isSafeInternalPath(node.path)) {
    return node.path;
  }
  for (const child of node.children ?? []) {
    const found = findFirstLeafNodePath(child);
    if (found) return found;
  }
  return undefined;
}

function buildDirectoryFirstPaths(nodes: readonly UserMenuNodeDto[]): Map<string, string> {
  const map = new Map<string, string>();
  const visit = (items: readonly UserMenuNodeDto[]) => {
    for (const node of items ?? []) {
      if (!node || typeof node !== 'object') continue;
      if (!isSafeInternalPath(node.path) && (node.children?.length ?? 0) > 0) {
        const firstPath = findFirstLeafNodePath(node);
        if (firstPath && node.code) {
          map.set(node.code, firstPath);
        }
      }
      if ((node.children?.length ?? 0) > 0) {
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
  const navigate = useNavigate();

  const currentFeatureRoute = useMemo(
    () => findFeatureRoute(location.pathname),
    [location.pathname],
  );
  const route = useMemo(() => ({ children: toMenuData(menus) }), [menus]);
  const directoryFirstPaths = useMemo(() => buildDirectoryFirstPaths(menus), [menus]);
  const { selectedKeys, openKeys } = useMemo(
    () => resolveMenuSelection(menus, location.pathname, currentFeatureRoute?.meta?.activeMenuPath),
    [currentFeatureRoute?.meta?.activeMenuPath, location.pathname, menus],
  );

  // Maintain user-toggled openKeys while ensuring ancestor directories of deep-linked routes stay expanded
  const [userOpenKeys, setUserOpenKeys] = useState<string[]>(openKeys);
  const [prevPathname, setPrevPathname] = useState(location.pathname);
  if (location.pathname !== prevPathname) {
    setPrevPathname(location.pathname);
    if (openKeys.some((k) => !userOpenKeys.includes(k))) {
      setUserOpenKeys(Array.from(new Set([...userOpenKeys, ...openKeys])));
    }
  }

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

  const activePageTitle = useMemo(
    () => resolvePageTitle(accessibleRoutes, location.pathname, currentFeatureRoute?.meta?.title),
    [accessibleRoutes, currentFeatureRoute?.meta?.title, location.pathname],
  );

  const documentTitle = activePageTitle ? `${activePageTitle} - ${siteName}` : siteName;

  useEffect(() => {
    document.title = documentTitle;
  }, [documentTitle]);

  const breadcrumbItems = useMemo(() => {
    const trail = buildBreadcrumbTrail(
      accessibleRoutes,
      location.pathname,
      currentFeatureRoute?.meta?.title,
    );
    return trail.map((item, idx) => {
      const isLast = idx === trail.length - 1;
      return {
        title: !isLast && item.path ? <Link to={item.path}>{item.title}</Link> : item.title,
      };
    });
  }, [accessibleRoutes, currentFeatureRoute?.meta?.title, location.pathname]);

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
        key: 'profile-center',
        icon: <UserOutlined />,
        label: '个人中心',
        onClick: () => navigate('/profile'),
      },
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
    [logout, navigate, user],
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
      menuProps={{
        openKeys: settings.layout === 'top' ? undefined : userOpenKeys,
        onOpenChange: (keys) => {
          setUserOpenKeys(keys.map(String));
        },
      }}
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
      pageTitleRender={() => documentTitle}
      actionsRender={(layoutProps) => {
        const hideAccountName = Boolean(layoutProps.collapsed && settings.layout === 'side');
        const userInitial = (user?.displayName || user?.userName || 'U').slice(0, 1).toUpperCase();
        return [
          <NotificationsPopover key="notifications" />,
          <Dropdown
            key="account"
            menu={{ items: userMenuItems }}
            placement="bottomRight"
            trigger={['click']}
            getPopupContainer={(trigger) =>
              trigger.closest<HTMLElement>('.ant-pro-layout-header-fixed-header') ?? document.body
            }
          >
            <Button type="text" aria-label="账户菜单" className="account-menu">
              <Space>
                <Avatar size="small" src={user?.avatarUrl ?? undefined}>
                  {userInitial}
                </Avatar>
                {!hideAccountName && (
                  <span className="account-name">{user?.displayName || user?.userName}</span>
                )}
              </Space>
            </Button>
          </Dropdown>,
        ];
      }}
    >
      <ErrorBoundary
        resetKey={`${location.pathname}${location.search}`}
        onNavigateHome={() => navigate('/')}
      >
        <Outlet />
      </ErrorBoundary>
      <ChangePasswordModal open={changePwdOpen} onClose={() => setChangePwdOpen(false)} />
      <ProSettingDrawer
        open={settingOpen}
        onOpenChange={setSettingOpen}
        settings={settings}
        onChange={updateSettings}
        onReset={resetSettings}
      />
    </ProLayout>
  );
};
