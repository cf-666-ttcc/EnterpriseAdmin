import React, { lazy, Suspense, useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { useQuery } from '@tanstack/react-query';
import { Alert, App as AntdApp, Avatar, Badge, Button, Dropdown, Space, Spin, Tooltip, Typography, type MenuProps } from 'antd';
import {
  DefaultFooter,
  ProLayout,
  type MenuDataItem,
} from '@ant-design/pro-components/layout';
import {
  GlobalOutlined,
  KeyOutlined,
  LogoutOutlined,
  RobotOutlined,
  SearchOutlined,
  StarFilled,
  StarOutlined,
  UserOutlined,
} from '@ant-design/icons';
import { Link, Outlet, useLocation, useNavigate } from 'react-router-dom';
import { useAuth } from '../providers/AuthContext';
import { useSiteBrand } from '../providers/BrandContext';
import { ErrorBoundary } from '../pages/ErrorBoundary';
import { findFeatureRoute, prefetchFeatureRoute } from '../router/features';
import { useLayoutSettings } from '../providers/LayoutSettingsContext';
import { collectAccessibleMenuEntries, MenuSearchModal } from './MenuSearchModal';
import { ProSettingDrawer } from './ProSettingDrawer';
import { useUserPreferences } from '../providers/UserPreferencesContext';
import { WorkbenchTabBar, type WorkbenchTabItem } from './WorkbenchTabBar';
import type { UserMenuNodeDto } from '@/api/types';
import { ChangePasswordModal } from '@/features/auth/components/ChangePasswordModal';
import { agentsApi } from '@/features/agents/api';
import { agentsKeys } from '@/features/agents/api/queryKeys';
import { NotificationsPopover } from '@/features/notifications/components/NotificationsPopover';
import { useAgentCopilot } from '@/shared/agent/context';
import { renderMenuIcon } from '@/shared/utils/iconRegistry';
import {
  buildBreadcrumbTrail,
  findAccessibleRoute,
  hasAccessibleRoutePattern,
  isSafeInternalPath,
  normalizePath,
  resolveMenuSelection,
  resolvePageTitle,
} from '@/shared/utils/navigation';
import { translateBreadcrumbTitle, useI18n, type AppLocale } from '@/shared/i18n';

function toMenuData(
  nodes: readonly UserMenuNodeDto[],
  translateMenuTitle: (code: string | null | undefined, title: string) => string,
): MenuDataItem[] {
  if (!Array.isArray(nodes)) return [];
  const result: MenuDataItem[] = [];
  for (const node of nodes) {
    if (!node || typeof node !== 'object' || typeof node.title !== 'string' || !node.title.trim()) {
      continue;
    }
    const safePath = isSafeInternalPath(node.path) ? node.path : undefined;
    const key = safePath ? normalizePath(safePath) : node.code;
    if (!key) continue;
    const children =
      Array.isArray(node.children) && node.children.length > 0
        ? toMenuData(node.children, translateMenuTitle)
        : undefined;
    result.push({
      key,
      path: safePath,
      name: translateMenuTitle(node.code, node.title),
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

const PRO_LAYOUT_MENU = { locale: false, autoClose: false } as const;

const AgentCopilotDrawer = lazy(() => import('@/features/agents/components/AgentCopilotDrawer'));

const OutletLoadingFallback: React.FC = () => (
  <div style={{ display: 'flex', justifyContent: 'center', alignItems: 'center', padding: '64px 0' }}>
    <Spin />
  </div>
);

export const AdminLayout: React.FC = () => {
  const { message } = AntdApp.useApp();
  const { locale, t, translateMenuTitle } = useI18n();
  const [changePwdOpen, setChangePwdOpen] = useState(false);
  const [settingOpen, setSettingOpen] = useState(false);
  const [searchOpen, setSearchOpen] = useState(false);
  const [fullscreen, setFullscreen] = useState(false);
  const [tabRefreshNonce, setTabRefreshNonce] = useState(0);
  const { user, menus, accessibleRoutes, logout, isModuleEnabled, hasPermission } = useAuth();
  const copilot = useAgentCopilot();
  const brand = useSiteBrand();
  const { settings, resolvedNavTheme, updateSettings, resetSettings } = useLayoutSettings();
  const { homePreferences, saveHomePreference, switchLocale } = useUserPreferences();
  const location = useLocation();
  const navigate = useNavigate();

  const [isDesktop, setIsDesktop] = useState<boolean>(() =>
    typeof window === 'undefined' ? true : window.innerWidth >= 768,
  );

  useEffect(() => {
    if (typeof window === 'undefined') return;
    const onResize = () => setIsDesktop(window.innerWidth >= 768);
    window.addEventListener('resize', onResize);
    return () => window.removeEventListener('resize', onResize);
  }, []);

  const currentFeatureRoute = useMemo(
    () => findFeatureRoute(location.pathname),
    [location.pathname],
  );

  const isAgentsBaseEligible = isModuleEnabled('agents') && hasPermission('agents.chat');
  const copilotCatalogQuery = useQuery({
    queryKey: agentsKeys.catalog,
    queryFn: ({ signal }) => agentsApi.getCatalog(signal),
    enabled: isAgentsBaseEligible,
    staleTime: 60_000,
  });

  const currentCopilotModuleKey =
    copilot?.pageContext?.moduleKey ?? currentFeatureRoute?.meta?.moduleKey ?? null;
  const currentModuleAiPolicy = currentCopilotModuleKey
    ? copilotCatalogQuery.data?.modulePolicies?.[currentCopilotModuleKey]
    : undefined;
  const canShowCopilot =
    isAgentsBaseEligible
    && (currentModuleAiPolicy
      ? currentModuleAiPolicy.isAiEnabled && currentModuleAiPolicy.enableCopilotEntry
      : true);

  // Global keyboard shortcuts: Ctrl/Cmd+K for menu search, Ctrl/Cmd+J for AI Copilot, Escape to exit fullscreen
  useEffect(() => {
    const onKeyDown = (event: KeyboardEvent) => {
      if ((event.ctrlKey || event.metaKey) && event.key.toLowerCase() === 'k') {
        event.preventDefault();
        setSearchOpen((prev) => !prev);
        return;
      }
      if ((event.ctrlKey || event.metaKey) && event.key.toLowerCase() === 'j' && canShowCopilot && copilot) {
        event.preventDefault();
        copilot.toggleCopilot();
        return;
      }
      if (event.key === 'Escape' && fullscreen) {
        setFullscreen(false);
      }
    };
    window.addEventListener('keydown', onKeyDown);
    return () => window.removeEventListener('keydown', onKeyDown);
  }, [canShowCopilot, copilot, fullscreen]);
  const route = useMemo(
    () => ({ children: toMenuData(menus, translateMenuTitle) }),
    [menus, translateMenuTitle],
  );
  const directoryFirstPaths = useMemo(() => buildDirectoryFirstPaths(menus), [menus]);
  const { selectedKeys, openKeys } = useMemo(
    () => resolveMenuSelection(menus, location.pathname, currentFeatureRoute?.meta?.activeMenuPath),
    [currentFeatureRoute?.meta?.activeMenuPath, location.pathname, menus],
  );

  const [userOpenKeys, setUserOpenKeys] = useState<string[]>(openKeys);
  const effectiveUserOpenKeys = useMemo(
    () => Array.from(new Set([...userOpenKeys, ...openKeys])),
    [openKeys, userOpenKeys],
  );

  const effectiveSelectedKeys = useMemo(() => {
    if (settings.layout === 'mix' && settings.splitMenus && openKeys.length > 0) {
      return [...openKeys, ...selectedKeys];
    }
    return selectedKeys;
  }, [openKeys, selectedKeys, settings.layout, settings.splitMenus]);

  const searchableMenus = useMemo(
    () => collectAccessibleMenuEntries(menus, accessibleRoutes, translateMenuTitle),
    [accessibleRoutes, menus, translateMenuTitle],
  );

  const validMenuCodeSet = useMemo(
    () => new Set(searchableMenus.map((item) => item.code)),
    [searchableMenus],
  );

  // Re-validate stored favorites on load/permission/module change and prune invalid codes with notice
  const lastPrunedKeyRef = useRef<string>('');
  useEffect(() => {
    if (searchableMenus.length === 0 || homePreferences.favorites.length === 0) return;
    const valid = homePreferences.favorites.filter((code) => validMenuCodeSet.has(code));
    if (valid.length === homePreferences.favorites.length) return;
    const removed = homePreferences.favorites.filter((code) => !validMenuCodeSet.has(code));
    const pruneSig = removed.join(',');
    if (lastPrunedKeyRef.current === pruneSig) return;
    lastPrunedKeyRef.current = pruneSig;
    saveHomePreference({ favorites: valid });
    void message.info({
      key: 'favorites-pruned',
      content: t('shell.favoritePruned', { names: removed.join(', ') }),
    });
  }, [homePreferences.favorites, message, saveHomePreference, searchableMenus.length, t, validMenuCodeSet]);

  const toggleFavorite = useCallback(
    (code: string) => {
      const current = homePreferences.favorites;
      const next = current.includes(code)
        ? current.filter((c) => c !== code)
        : [...current, code];
      saveHomePreference({ favorites: next });
    },
    [homePreferences.favorites, saveHomePreference],
  );

  const currentAccessible = useMemo(
    () => findAccessibleRoute(accessibleRoutes, location.pathname),
    [accessibleRoutes, location.pathname],
  );

  const canFavoriteCurrent = Boolean(
    currentAccessible?.code &&
      currentAccessible.path !== '/' &&
      !currentAccessible.path.includes(':') &&
      validMenuCodeSet.has(currentAccessible.code),
  );
  const isCurrentFavorite = Boolean(
    currentAccessible?.code && homePreferences.favorites.includes(currentAccessible.code),
  );

  const siteName = brand.siteName || t('shell.defaultSiteName');
  const effectivePrimaryColor = settings.colorPrimary ?? brand.primaryColor;

  const fallbackMetaTitle = currentFeatureRoute?.meta?.titleKey
    ? t(currentFeatureRoute.meta.titleKey)
    : currentFeatureRoute?.meta?.title;

  const activePageTitle = useMemo(() => {
    if (currentAccessible) {
      return translateMenuTitle(currentAccessible.code, currentAccessible.title);
    }
    const raw = resolvePageTitle(accessibleRoutes, location.pathname, fallbackMetaTitle);
    return raw ? translateBreadcrumbTitle(raw, locale) : undefined;
  }, [accessibleRoutes, currentAccessible, fallbackMetaTitle, locale, location.pathname, translateMenuTitle]);

  const documentTitle = activePageTitle ? `${activePageTitle} - ${siteName}` : siteName;

  useEffect(() => {
    document.title = documentTitle;
  }, [documentTitle]);

  const breadcrumbItems = useMemo(() => {
    const trail = buildBreadcrumbTrail(
      accessibleRoutes,
      location.pathname,
      fallbackMetaTitle,
    );
    return trail.map((item, idx) => {
      const isLast = idx === trail.length - 1;
      const label =
        idx === 0
          ? t('shell.workbench')
          : isLast && currentAccessible
            ? translateMenuTitle(currentAccessible.code, currentAccessible.title)
            : translateBreadcrumbTitle(item.title, locale);
      return {
        title: !isLast && item.path ? <Link to={item.path}>{label}</Link> : label,
      };
    });
  }, [accessibleRoutes, currentAccessible, fallbackMetaTitle, locale, location.pathname, t, translateMenuTitle]);

  const allowedPathSet = useMemo(
    () => new Set(accessibleRoutes.map((r) => normalizePath(r.path))),
    [accessibleRoutes],
  );

  const isRouteAllowed = useCallback(
    (path: string) => {
      const norm = normalizePath(path);
      if (norm === '/') return true;
      const registered = findFeatureRoute(norm);
      if (registered?.meta?.moduleKey && !isModuleEnabled(registered.meta.moduleKey)) {
        return false;
      }
      if (accessibleRoutes.length === 0) return true;
      return (
        hasAccessibleRoutePattern(accessibleRoutes, norm) ||
        Boolean(findAccessibleRoute(accessibleRoutes, norm))
      );
    },
    [accessibleRoutes, isModuleEnabled],
  );

  const resolveTabTitle = useCallback(
    (tab: WorkbenchTabItem) => {
      if (tab.key === '/') return t('shell.workbench');
      const matched = findAccessibleRoute(accessibleRoutes, tab.key);
      if (matched) {
        return translateMenuTitle(matched.code, matched.title);
      }
      const feature = findFeatureRoute(tab.key);
      if (feature?.meta?.titleKey) {
        return t(feature.meta.titleKey);
      }
      return translateBreadcrumbTitle(tab.fallbackTitle, locale);
    },
    [accessibleRoutes, locale, t, translateMenuTitle],
  );

  const localeMenuItems = useMemo<MenuProps['items']>(
    () => [
      {
        key: 'zh-CN',
        label: t('common.localeZhCN'),
        onClick: () => void switchLocale('zh-CN' as AppLocale),
      },
      {
        key: 'en-US',
        label: t('common.localeEnUS'),
        onClick: () => void switchLocale('en-US' as AppLocale),
      },
    ],
    [switchLocale, t],
  );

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
              {user?.roles.join(', ') || t('shell.defaultRole')}
            </Typography.Text>
          </div>
        ),
      },
      { type: 'divider' },
      {
        key: 'profile-center',
        icon: <UserOutlined />,
        label: t('shell.personalCenter'),
        onClick: () => navigate('/profile'),
      },
      {
        key: 'change-password',
        icon: <KeyOutlined />,
        label: t('shell.changePassword'),
        onClick: () => setChangePwdOpen(true),
      },
      {
        key: 'logout',
        icon: <LogoutOutlined />,
        label: t('shell.logout'),
        danger: true,
        onClick: () => {
          void logout();
        },
      },
    ],
    [logout, navigate, t, user],
  );

  const handleCollapse = useCallback(
    (collapsed: boolean) => {
      if (isDesktop && settings.layout !== 'top') {
        updateSettings({ siderCollapsed: collapsed });
      }
    },
    [isDesktop, settings.layout, updateSettings],
  );

  const handleOpenChange = useCallback((keys: string[]) => {
    setUserOpenKeys(keys.map(String));
  }, []);

  const menuProps = useMemo(
    () => ({
      openKeys: settings.layout === 'top' ? undefined : effectiveUserOpenKeys,
      onOpenChange: handleOpenChange,
    }),
    [effectiveUserOpenKeys, handleOpenChange, settings.layout],
  );

  const menuItemRender = useCallback(
    (item: MenuDataItem & { isMobile?: boolean; onClick?: () => void }, dom: React.ReactNode) => {
      const dirTarget =
        settings.layout === 'mix' && settings.splitMenus && item.key
          ? directoryFirstPaths.get(String(item.key))
          : undefined;
      const targetPath = dirTarget ?? (isSafeInternalPath(item.path) ? item.path : undefined);
      return targetPath ? (
        <Link
          to={targetPath}
          onMouseEnter={() => prefetchFeatureRoute(targetPath)}
          onFocus={() => prefetchFeatureRoute(targetPath)}
          onClick={item.isMobile ? item.onClick : undefined}
        >
          {dom}
        </Link>
      ) : (
        dom
      );
    },
    [directoryFirstPaths, settings.layout, settings.splitMenus],
  );

  const breadcrumbRender = useCallback(() => breadcrumbItems, [breadcrumbItems]);
  const itemRender = useCallback((item: { title?: React.ReactNode }) => item.title, []);
  const pageTitleRender = useCallback(() => documentTitle, [documentTitle]);

  const footerRender = useMemo(
    () =>
      fullscreen || settings.footerRender === false
        ? (false as const)
        : () => <DefaultFooter copyright={`${new Date().getFullYear()} ${siteName}`} links={false} />,
    [fullscreen, settings.footerRender, siteName],
  );

  const currentAccessibleCode = currentAccessible?.code;
  const userAvatarUrl = user?.avatarUrl;
  const userDisplayName = user?.displayName;
  const userName = user?.userName;

  const actionsRender = useCallback(
    (layoutProps: { collapsed?: boolean }) => {
      const hideAccountName = Boolean(layoutProps.collapsed && settings.layout === 'side');
      const userInitial = (userDisplayName || userName || 'U').slice(0, 1).toUpperCase();
      return [
        <Tooltip key="menu-search" title={`${t('shell.menuSearchTrigger')} (${t('shell.menuSearchShortcut')})`}>
          <Button
            type="text"
            icon={<SearchOutlined />}
            aria-label={t('shell.menuSearchTrigger')}
            data-testid="header-menu-search-btn"
            onClick={() => setSearchOpen(true)}
          />
        </Tooltip>,
        canFavoriteCurrent ? (
          <Tooltip
            key="favorite-current"
            title={isCurrentFavorite ? t('shell.favoriteRemove') : t('shell.favoriteAdd')}
          >
            <Button
              type="text"
              icon={isCurrentFavorite ? <StarFilled style={{ color: '#faad14' }} /> : <StarOutlined />}
              aria-label={isCurrentFavorite ? t('shell.favoriteRemove') : t('shell.favoriteAdd')}
              aria-pressed={isCurrentFavorite}
              data-testid="header-favorite-btn"
              onClick={() => currentAccessibleCode && toggleFavorite(currentAccessibleCode)}
            />
          </Tooltip>
        ) : null,
        <Dropdown
          key="locale-switch"
          trigger={['click']}
          placement="bottomRight"
          menu={{ items: localeMenuItems, selectedKeys: [locale] }}
        >
          <Button
            type="text"
            icon={<GlobalOutlined />}
            aria-label={t('shell.localeSwitchLabel')}
            data-testid="header-locale-btn"
          />
        </Dropdown>,
        canShowCopilot && copilot ? (
          <Tooltip key="copilot" title={`${t('shell.copilotTrigger')} (${t('shell.copilotShortcut')})`}>
            <Badge
              count={copilot.pendingApprovalCount}
              dot={copilot.pendingApprovalCount === 0 && copilot.hasActiveRun}
              size="small"
              offset={[-5, 5]}
            >
              <Button
                type="text"
                icon={<RobotOutlined />}
                aria-label={t('shell.copilotTrigger')}
                data-testid="header-copilot-btn"
                onClick={copilot.toggleCopilot}
              />
            </Badge>
          </Tooltip>
        ) : null,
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
          <Button type="text" aria-label={t('shell.accountMenu')} className="account-menu">
            <Space>
              <Avatar size="small" src={userAvatarUrl ?? undefined}>
                {userInitial}
              </Avatar>
              {!hideAccountName && (
                <span className="account-name">{userDisplayName || userName}</span>
              )}
            </Space>
          </Button>
        </Dropdown>,
      ].filter(Boolean);
    },
    [
      canFavoriteCurrent,
      canShowCopilot,
      copilot,
      currentAccessibleCode,
      isCurrentFavorite,
      locale,
      localeMenuItems,
      settings.layout,
      t,
      toggleFavorite,
      userAvatarUrl,
      userDisplayName,
      userName,
      userMenuItems,
    ],
  );

  const handleToggleFullscreen = useCallback(() => setFullscreen((prev) => !prev), []);
  const handleRefreshCurrentTab = useCallback(() => setTabRefreshNonce((n) => n + 1), []);
  const handleNavigateHome = useCallback(() => navigate('/'), [navigate]);
  const handleCloseChangePwd = useCallback(() => setChangePwdOpen(false), []);
  const handleCloseSearch = useCallback(() => setSearchOpen(false), []);

  return (
    <div className={fullscreen ? 'workbench-fullscreen' : undefined} data-fullscreen={fullscreen ? 'true' : undefined}>
      <ProLayout
        title={siteName}
        logo={brand.logoUrl}
        layout={settings.layout}
        navTheme={resolvedNavTheme}
        colorPrimary={effectivePrimaryColor}
        contentWidth={settings.contentWidth}
        fixedHeader={settings.fixedHeader}
        fixSiderbar={settings.fixSiderbar}
        siderMenuType={settings.siderMenuType}
        splitMenus={settings.splitMenus}
        collapsed={settings.layout !== 'top' && isDesktop ? settings.siderCollapsed : undefined}
        onCollapse={handleCollapse}
        headerRender={fullscreen ? false : undefined}
        menuRender={fullscreen ? false : undefined}
        headerTitleRender={settings.menuHeaderRender === false ? false : undefined}
        menuHeaderRender={settings.menuHeaderRender}
        footerRender={footerRender}
        siderWidth={224}
        route={route}
        location={location}
        menu={PRO_LAYOUT_MENU}
        selectedKeys={effectiveSelectedKeys}
        menuProps={menuProps}
        menuItemRender={menuItemRender}
        breadcrumbRender={breadcrumbRender}
        itemRender={itemRender}
        pageTitleRender={pageTitleRender}
        actionsRender={actionsRender}
      >
        {brand.maintenanceModeEnabled && (
          <Alert
            banner
            type="warning"
            showIcon
            title={t('shell.maintenanceBannerAdmin')}
          />
        )}
        {brand.siteBannerEnabled && brand.siteBannerMessage && (
          <Alert
            banner
            closable
            type={brand.siteBannerLevel}
            showIcon
            title={brand.siteBannerMessage}
          />
        )}
        {isDesktop && (
          <WorkbenchTabBar
            resolveTabTitle={resolveTabTitle}
            allowedPaths={allowedPathSet}
            isRouteAllowed={isRouteAllowed}
            fullscreen={fullscreen}
            onToggleFullscreen={handleToggleFullscreen}
            onRefreshCurrentTab={handleRefreshCurrentTab}
            currentMenuCode={currentAccessible?.code}
            currentFallbackTitle={activePageTitle ?? t('shell.workbench')}
          />
        )}
        <ErrorBoundary
          resetKey={`${location.pathname}${location.search}:${tabRefreshNonce}`}
          onNavigateHome={handleNavigateHome}
        >
          <Suspense fallback={<OutletLoadingFallback />}>
            <React.Fragment key={tabRefreshNonce}>
              <Outlet />
            </React.Fragment>
          </Suspense>
        </ErrorBoundary>
        <ChangePasswordModal open={changePwdOpen} onClose={handleCloseChangePwd} />
        <MenuSearchModal
          open={searchOpen}
          onClose={handleCloseSearch}
          entries={searchableMenus}
          favorites={homePreferences.favorites}
          onToggleFavorite={toggleFavorite}
        />
        {!fullscreen && (
          <ProSettingDrawer
            open={settingOpen}
            onOpenChange={setSettingOpen}
            settings={settings}
            onChange={updateSettings}
            onReset={resetSettings}
          />
        )}
        {canShowCopilot && copilot?.open && (
          <Suspense fallback={null}>
            <AgentCopilotDrawer />
          </Suspense>
        )}
      </ProLayout>
    </div>
  );
};
