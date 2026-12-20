import React, { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { App as AntdApp, Button, Dropdown, Modal, Radio, Space, Tooltip, type MenuProps } from 'antd';
import {
  CloseOutlined,
  FullscreenExitOutlined,
  FullscreenOutlined,
  HomeOutlined,
  MoreOutlined,
  PushpinOutlined,
  ReloadOutlined,
} from '@ant-design/icons';
import { useLocation, useNavigate } from 'react-router-dom';
import { useDirtyGuardRegistry } from '@/shared/hooks/useDirtyGuard';
import { normalizePath } from '@/shared/utils/navigation';
import { useI18n } from '@/shared/i18n';
import { findFeatureRoute, prefetchFeatureRoute } from '../router/features';

export const MAX_WORKBENCH_TABS = 12;

export interface WorkbenchTabItem {
  /** Tab key: static route pattern for list routes, concrete pathname for parameterized detail routes. */
  key: string;
  /** Full relative navigation target (pathname + search). */
  fullPath: string;
  /** Menu code when resolved from accessibleRoutes (allows live title refresh on rename/locale switch). */
  menuCode?: string;
  /** Static fallback title key or string. */
  fallbackTitle: string;
  pinned: boolean;
  lastUsedAt: number;
}

export interface TabBarProps {
  resolveTabTitle: (tab: WorkbenchTabItem) => string;
  allowedPaths: ReadonlySet<string>;
  isRouteAllowed: (path: string) => boolean;
  fullscreen: boolean;
  onToggleFullscreen: () => void;
  onRefreshCurrentTab: () => void;
  currentMenuCode?: string;
  currentFallbackTitle: string;
}

function resolveTabKey(pathname: string): string {
  const norm = normalizePath(pathname);
  const route = findFeatureRoute(norm);
  if (route && !route.path.includes(':')) {
    return normalizePath(route.path);
  }
  return norm;
}

function createHomeTab(now: number): WorkbenchTabItem {
  return {
    key: '/',
    fullPath: '/',
    menuCode: 'menu.dashboard',
    fallbackTitle: '工作台',
    pinned: true,
    lastUsedAt: now,
  };
}

export const WorkbenchTabBar: React.FC<TabBarProps> = React.memo(({
  resolveTabTitle,
  allowedPaths,
  isRouteAllowed,
  fullscreen,
  onToggleFullscreen,
  onRefreshCurrentTab,
  currentMenuCode,
  currentFallbackTitle,
}) => {
  const { modal, message } = AntdApp.useApp();
  const { t } = useI18n();
  const location = useLocation();
  const navigate = useNavigate();
  const { dirtyTabKeys, isTabDirty, clearTabDirty } = useDirtyGuardRegistry();

  const [tabs, setTabs] = useState<WorkbenchTabItem[]>(() => [createHomeTab(1)]);
  const [evictPrompt, setEvictPrompt] = useState<{
    pendingTab: WorkbenchTabItem;
    selectedKey: string;
  } | null>(null);
  const scrollContainerRef = useRef<HTMLDivElement | null>(null);
  const tabsRef = useRef(tabs);
  const sequenceRef = useRef(2);
  const lastSyncSigRef = useRef('');
  const lastDisallowedSigRef = useRef('');

  useEffect(() => {
    tabsRef.current = tabs;
  }, [tabs]);

  const activeKey = useMemo(() => resolveTabKey(location.pathname), [location.pathname]);

  useEffect(() => {
    const activeEl = scrollContainerRef.current?.querySelector<HTMLElement>('[aria-selected="true"]');
    activeEl?.scrollIntoView?.({ behavior: 'smooth', block: 'nearest', inline: 'nearest' });
  }, [activeKey, tabs.length]);
  const fullPath = `${normalizePath(location.pathname)}${location.search}`;
  const syncSig = `${activeKey}|${fullPath}|${currentMenuCode ?? ''}|${currentFallbackTitle}`;

  useEffect(() => {
    if (syncSig === lastSyncSigRef.current) return;
    lastSyncSigRef.current = syncSig;
    const now = ++sequenceRef.current;
    const currentTabs = tabsRef.current;
    const existingIdx = currentTabs.findIndex((item) => item.key === activeKey);
    if (existingIdx >= 0) {
      const next = [...currentTabs];
      const existing = next[existingIdx]!;
      next[existingIdx] = {
        ...existing,
        fullPath,
        menuCode: currentMenuCode ?? existing.menuCode,
        fallbackTitle: currentFallbackTitle || existing.fallbackTitle,
        lastUsedAt: now,
      };
      tabsRef.current = next;
      setTabs(next);
    } else {
      const newTab: WorkbenchTabItem = {
        key: activeKey,
        fullPath,
        menuCode: currentMenuCode,
        fallbackTitle: currentFallbackTitle,
        pinned: activeKey === '/',
        lastUsedAt: now,
      };

      if (currentTabs.length < MAX_WORKBENCH_TABS) {
        const next = [...currentTabs, newTab];
        tabsRef.current = next;
        setTabs(next);
      } else {
        const cleanCandidates = currentTabs
          .filter((item) => !item.pinned && !isTabDirty(item.key))
          .sort((a, b) => a.lastUsedAt - b.lastUsedAt);

        if (cleanCandidates.length > 0) {
          const victimKey = cleanCandidates[0]!.key;
          const next = [...currentTabs.filter((item) => item.key !== victimKey), newTab];
          tabsRef.current = next;
          setTabs(next);
        } else {
          const closable = currentTabs.filter((item) => !item.pinned);
          if (closable.length > 0) {
            setEvictPrompt({ pendingTab: newTab, selectedKey: closable[0]!.key });
          }
        }
      }
    }
  }, [activeKey, currentFallbackTitle, currentMenuCode, fullPath, isTabDirty, syncSig]);

  // Derive disallowed tabs cleanly and clear dirty guards + notify in effect
  const disallowedTabKeys = useMemo(() => {
    if (allowedPaths.size === 0) return [];
    return tabs
      .filter((item) => !item.pinned && !isRouteAllowed(item.key))
      .map((item) => item.key);
  }, [allowedPaths, isRouteAllowed, tabs]);

  const disallowedSig = disallowedTabKeys.join('|');
  useEffect(() => {
    if (!disallowedSig || disallowedSig === lastDisallowedSigRef.current) return;
    lastDisallowedSigRef.current = disallowedSig;
    const removeSet = new Set(disallowedTabKeys);
    setTabs((prev) => {
      const next = prev.filter((item) => item.pinned || !removeSet.has(item.key));
      tabsRef.current = next;
      return next;
    });
  }, [disallowedSig, disallowedTabKeys]);

  useEffect(() => {
    if (disallowedTabKeys.length === 0) return;
    for (const key of disallowedTabKeys) {
      clearTabDirty(key);
    }
    void message.info({ key: 'tabs-module-pruned', content: t('shell.tabClosedByModule') });
  }, [clearTabDirty, disallowedTabKeys, message, t]);

  const removeTabs = useCallback(
    (keysToRemove: readonly string[]) => {
      if (keysToRemove.length === 0) return;
      const removeSet = new Set(keysToRemove);
      for (const key of removeSet) {
        clearTabDirty(key);
      }
      setTabs((prev) => {
        const next = prev.filter((item) => item.pinned || !removeSet.has(item.key));
        if (removeSet.has(activeKey)) {
          const fallback = next.at(-1) ?? createHomeTab(1);
          window.setTimeout(() => navigate(fallback.fullPath), 0);
        }
        return next.length > 0 ? next : [createHomeTab(1)];
      });
    },
    [activeKey, clearTabDirty, navigate],
  );

  const requestCloseKeys = useCallback(
    (candidateKeys: readonly string[]) => {
      const closableKeys = candidateKeys.filter((key) => {
        const found = tabs.find((item) => item.key === key);
        return Boolean(found && !found.pinned);
      });
      if (closableKeys.length === 0) return;

      const dirtyKeys = closableKeys.filter((key) => isTabDirty(key));
      if (dirtyKeys.length === 0) {
        removeTabs(closableKeys);
        return;
      }

      const firstDirtyTab = tabs.find((item) => item.key === dirtyKeys[0]);
      const title = firstDirtyTab ? resolveTabTitle(firstDirtyTab) : dirtyKeys[0]!;
      modal.confirm({
        title: t('shell.tabDirtyCloseTitle'),
        content: t('shell.tabDirtyCloseDesc', { title }),
        okText: t('shell.tabDirtyCloseOk'),
        okType: 'danger',
        cancelText: t('common.cancel'),
        onOk: () => removeTabs(closableKeys),
      });
    },
    [isTabDirty, modal, removeTabs, resolveTabTitle, t, tabs],
  );

  const closeOthersFor = useCallback(
    (targetKey: string) => {
      const targets = tabs
        .filter((item) => !item.pinned && item.key !== targetKey)
        .map((item) => item.key);
      requestCloseKeys(targets);
    },
    [requestCloseKeys, tabs],
  );

  const closeRightFor = useCallback(
    (targetKey: string) => {
      const idx = tabs.findIndex((item) => item.key === targetKey);
      if (idx < 0) return;
      const targets = tabs
        .slice(idx + 1)
        .filter((item) => !item.pinned)
        .map((item) => item.key);
      requestCloseKeys(targets);
    },
    [requestCloseKeys, tabs],
  );

  const closeAll = useCallback(() => {
    const targets = tabs.filter((item) => !item.pinned).map((item) => item.key);
    requestCloseKeys(targets);
  }, [requestCloseKeys, tabs]);

  const buildMenuItems = useCallback(
    (targetKey: string, includeCloseCurrent: boolean): MenuProps['items'] => {
      const targetTab = tabs.find((item) => item.key === targetKey);
      const idx = tabs.findIndex((item) => item.key === targetKey);
      const hasClosableOthers = tabs.some((item) => !item.pinned && item.key !== targetKey);
      const hasClosableRight = idx >= 0 && tabs.slice(idx + 1).some((item) => !item.pinned);
      const hasAnyClosable = tabs.some((item) => !item.pinned);

      return [
        {
          key: 'refresh',
          icon: <ReloadOutlined />,
          label: t('shell.tabRefresh'),
          disabled: targetKey !== activeKey,
          onClick: onRefreshCurrentTab,
        },
        ...(includeCloseCurrent
          ? [
              {
                key: 'close-current',
                icon: <CloseOutlined />,
                label: t('shell.tabClose'),
                disabled: !targetTab || targetTab.pinned,
                onClick: () => requestCloseKeys([targetKey]),
              },
            ]
          : []),
        { type: 'divider' as const },
        {
          key: 'close-others',
          label: t('shell.tabCloseOthers'),
          disabled: !hasClosableOthers,
          onClick: () => closeOthersFor(targetKey),
        },
        {
          key: 'close-right',
          label: t('shell.tabCloseRight'),
          disabled: !hasClosableRight,
          onClick: () => closeRightFor(targetKey),
        },
        {
          key: 'close-all',
          label: t('shell.tabCloseAll'),
          disabled: !hasAnyClosable,
          onClick: closeAll,
        },
      ];
    },
    [activeKey, closeAll, closeOthersFor, closeRightFor, onRefreshCurrentTab, requestCloseKeys, t, tabs],
  );

  const actionMenuItems = useMemo<MenuProps['items']>(
    () => buildMenuItems(activeKey, false),
    [activeKey, buildMenuItems],
  );

  const handleWheel = useCallback((event: React.WheelEvent<HTMLDivElement>) => {
    const container = scrollContainerRef.current;
    if (!container || container.scrollWidth <= container.clientWidth) return;
    if (Math.abs(event.deltaY) > Math.abs(event.deltaX) && event.deltaY !== 0) {
      container.scrollLeft += event.deltaY;
    }
  }, []);

  return (
    <>
      <div
        className="workbench-tabbar"
        role="tablist"
        aria-label={t('shell.workbenchTabs')}
        data-testid="workbench-tabbar"
      >
        <div
          ref={scrollContainerRef}
          className="workbench-tabbar-scroll"
          onWheel={handleWheel}
        >
          {tabs.map((tab) => {
            const isActive = tab.key === activeKey;
            const isDirty = dirtyTabKeys.has(tab.key);
            const label = resolveTabTitle(tab);
            return (
              <Dropdown
                key={tab.key}
                trigger={['contextMenu']}
                menu={{ items: buildMenuItems(tab.key, true) }}
              >
                <div
                  role="tab"
                  aria-selected={isActive}
                  data-testid={`workbench-tab-${tab.key}`}
                  className={isActive ? 'workbench-tab workbench-tab-active' : 'workbench-tab'}
                  onMouseDown={(e) => {
                    if (e.button === 1 && !tab.pinned) {
                      e.preventDefault();
                    }
                  }}
                  onAuxClick={(e) => {
                    if (e.button === 1 && !tab.pinned) {
                      e.preventDefault();
                      requestCloseKeys([tab.key]);
                    }
                  }}
                >
                  <button
                    type="button"
                    className="workbench-tab-trigger"
                    title={label}
                    onMouseEnter={() => prefetchFeatureRoute(tab.key)}
                    onFocus={() => prefetchFeatureRoute(tab.key)}
                    onClick={() => navigate(tab.fullPath)}
                  >
                    {tab.key === '/' ? (
                      <HomeOutlined className="workbench-tab-pin-icon" />
                    ) : tab.pinned ? (
                      <PushpinOutlined className="workbench-tab-pin-icon" />
                    ) : null}
                    <span className="workbench-tab-label">{label}</span>
                    {isDirty && (
                      <span
                        className="workbench-tab-dirty-dot"
                        title={t('shell.tabDirtyBadge')}
                        aria-label={t('shell.tabDirtyBadge')}
                      />
                    )}
                  </button>
                  {!tab.pinned && (
                    <button
                      type="button"
                      className="workbench-tab-close"
                      aria-label={`${t('shell.tabClose')} ${label}`}
                      data-testid={`workbench-tab-close-${tab.key}`}
                      onClick={(e) => {
                        e.stopPropagation();
                        requestCloseKeys([tab.key]);
                      }}
                    >
                      <CloseOutlined style={{ fontSize: 10 }} />
                    </button>
                  )}
                </div>
              </Dropdown>
            );
          })}
        </div>

        <span className="workbench-tabbar-divider" aria-hidden="true" />
        <Space size={4} className="workbench-tabbar-actions">
          <Tooltip title={t('shell.tabRefresh')}>
            <Button
              size="small"
              type="text"
              icon={<ReloadOutlined />}
              aria-label={t('shell.tabRefresh')}
              data-testid="workbench-tab-refresh"
              onClick={onRefreshCurrentTab}
            />
          </Tooltip>
          <Tooltip title={fullscreen ? t('shell.tabFullscreenExit') : t('shell.tabFullscreenEnter')}>
            <Button
              size="small"
              type="text"
              icon={fullscreen ? <FullscreenExitOutlined /> : <FullscreenOutlined />}
              aria-label={fullscreen ? t('shell.tabFullscreenExit') : t('shell.tabFullscreenEnter')}
              data-testid="workbench-tab-fullscreen"
              onClick={onToggleFullscreen}
            />
          </Tooltip>
          <Dropdown trigger={['click']} menu={{ items: actionMenuItems }}>
            <Button
              size="small"
              type="text"
              icon={<MoreOutlined />}
              aria-label={t('common.actions')}
              data-testid="workbench-tab-more"
            />
          </Dropdown>
        </Space>
      </div>

      <Modal
        open={Boolean(evictPrompt)}
        title={t('shell.tabLimitTitle', { max: MAX_WORKBENCH_TABS })}
        okText={t('shell.tabLimitCloseAndOpen')}
        cancelText={t('common.cancel')}
        onCancel={() => {
          setEvictPrompt(null);
          const fallback = tabs.find((item) => item.key !== activeKey) ?? tabs[0];
          if (fallback) navigate(fallback.fullPath);
        }}
        onOk={() => {
          if (!evictPrompt) return;
          const { pendingTab, selectedKey } = evictPrompt;
          clearTabDirty(selectedKey);
          setTabs((prev) => [...prev.filter((item) => item.key !== selectedKey), pendingTab]);
          setEvictPrompt(null);
        }}
      >
        {evictPrompt && (
          <Space orientation="vertical" size={12} style={{ width: '100%' }}>
            <div>
              {t('shell.tabLimitDesc', { target: resolveTabTitle(evictPrompt.pendingTab) })}
            </div>
            <Radio.Group
              value={evictPrompt.selectedKey}
              onChange={(e) =>
                setEvictPrompt((prev) => (prev ? { ...prev, selectedKey: e.target.value } : null))
              }
            >
              <Space orientation="vertical">
                {tabs
                  .filter((item) => !item.pinned)
                  .map((item) => (
                    <Radio key={item.key} value={item.key}>
                      {resolveTabTitle(item)} ({item.key})
                    </Radio>
                  ))}
              </Space>
            </Radio.Group>
          </Space>
        )}
      </Modal>
    </>
  );
});
