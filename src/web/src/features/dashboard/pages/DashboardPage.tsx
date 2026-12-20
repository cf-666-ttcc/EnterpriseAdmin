import React, { Suspense, useCallback, useMemo, useState } from 'react';
import {
  Alert,
  Avatar,
  Button,
  Col,
  Drawer,
  Empty,
  Row,
  Skeleton,
  Space,
  Switch,
  Tag,
  Typography,
} from 'antd';
import { PageContainer } from '@ant-design/pro-components/layout';
import { ProCard } from '@ant-design/pro-components/card';
import {
  ArrowDownOutlined,
  ArrowRightOutlined,
  ArrowUpOutlined,
  BellOutlined,
  ScheduleOutlined,
  SettingOutlined,
  StarFilled,
  StarOutlined,
  UndoOutlined,
  UserOutlined,
} from '@ant-design/icons';
import { Link } from 'react-router-dom';
import { useAuth } from '@/app/providers/AuthContext';
import { ErrorBoundary } from '@/app/pages/ErrorBoundary';
import { dashboardCards, dashboardShortcuts, dashboardWidgets } from '@/app/router/features';
import { collectAccessibleMenuEntries } from '@/app/layout/MenuSearchModal';
import { useUserPreferences } from '@/app/providers/UserPreferencesContext';
import { arrayMove } from '@dnd-kit/sortable';
import { SortableList } from '@/shared/components/SortableList';
import { DeferredMount } from '@/shared/components/DeferredMount';
import { isSafeInternalPath } from '@/shared/utils/navigation';
import { renderMenuIcon } from '@/shared/utils/iconRegistry';
import { useI18n } from '@/shared/i18n';

interface CardEntry {
  key: string;
  title: string;
  render: () => React.ReactNode;
}

export const DashboardPage: React.FC = () => {
  const { t, translateMenuTitle } = useI18n();
  const { user, hasPermission, accessibleRoutes, hasMenuPath, menus, isModuleEnabled } = useAuth();
  const { homePreferences, saveHomePreference } = useUserPreferences();
  const [customizeOpen, setCustomizeOpen] = useState(false);

  const searchableMenus = useMemo(
    () => collectAccessibleMenuEntries(menus, accessibleRoutes, translateMenuTitle),
    [accessibleRoutes, menus, translateMenuTitle],
  );

  const menuByCode = useMemo(
    () => new Map(searchableMenus.map((entry) => [entry.code, entry])),
    [searchableMenus],
  );

  const favoriteEntries = useMemo(
    () =>
      homePreferences.favorites
        .map((code) => menuByCode.get(code))
        .filter((entry): entry is NonNullable<typeof entry> => Boolean(entry)),
    [homePreferences.favorites, menuByCode],
  );

  const favoriteSet = useMemo(() => new Set(homePreferences.favorites), [homePreferences.favorites]);

  const toggleFavorite = useCallback(
    (code: string) => {
      const next = favoriteSet.has(code)
        ? homePreferences.favorites.filter((c) => c !== code)
        : [...homePreferences.favorites, code];
      saveHomePreference({ favorites: next });
    },
    [favoriteSet, homePreferences.favorites, saveHomePreference],
  );

  const moduleShortcuts = dashboardShortcuts
    .filter(({ permissionCode, path, moduleKey }) => {
      if (moduleKey && !isModuleEnabled(moduleKey)) return false;
      const permitted = !permissionCode || hasPermission(permissionCode);
      const routeAllowed = !accessibleRoutes.length || hasMenuPath(path);
      return permitted && routeAllowed;
    })
    .map(({ path, name, nameKey, iconKey }) => ({
      path,
      name: nameKey ? t(nameKey) : name,
      icon: renderMenuIcon(iconKey),
    }));

  const coreShortcuts = [
    { path: '/profile', name: t('shell.personalCenter'), icon: <UserOutlined /> },
    { path: '/jobs', name: translateMenuTitle('menu.jobs', '任务中心'), icon: <ScheduleOutlined /> },
    { path: '/notifications', name: translateMenuTitle('menu.notifications', '站内通知'), icon: <BellOutlined /> },
  ].filter(({ path }) => !accessibleRoutes.length || hasMenuPath(path));

  const shortcuts = [...moduleShortcuts, ...coreShortcuts];
  const authorizedGroups = menus.filter((group) => group.children.length > 0);
  const topLevelAuthorizedLinks = menus.filter(
    (item) => item.children.length === 0 && isSafeInternalPath(item.path) && item.path !== '/',
  );
  const userInitial = (user?.displayName || user?.userName || 'U').slice(0, 1).toUpperCase();

  // Combine core cards + eligible module-registered cards (zero requests for disabled/unauthorized modules)
  const eligibleCards = useMemo<CardEntry[]>(() => {
    const moduleCardEntries: CardEntry[] = dashboardCards
      .filter((spec) => {
        if (spec.moduleKey && !isModuleEnabled(spec.moduleKey)) return false;
        if (spec.requiredPermission && !hasPermission(spec.requiredPermission)) return false;
        if (spec.targetPath && accessibleRoutes.length > 0 && !hasMenuPath(spec.targetPath)) {
          return false;
        }
        return true;
      })
      .map((spec) => ({
        key: spec.key,
        title: t(spec.titleKey),
        render: () => {
          const CardComponent = spec.Component;
          return (
            <DeferredMount
              fallback={
                <ProCard title={t(spec.titleKey)}>
                  <Skeleton active paragraph={{ rows: 3 }} />
                </ProCard>
              }
            >
              <ErrorBoundary key={spec.key}>
                <Suspense
                  fallback={
                    <ProCard title={t(spec.titleKey)}>
                      <Skeleton active paragraph={{ rows: 3 }} />
                    </ProCard>
                  }
                >
                  <div data-testid={`dashboard-card-${spec.key}`}>
                    <CardComponent />
                  </div>
                </Suspense>
              </ErrorBoundary>
            </DeferredMount>
          );
        },
      }));

    const entries: CardEntry[] = [
      ...moduleCardEntries,
      {
        key: 'core.authorized-entries',
        title: t('dashboard.cardWelcomeTitle'),
        render: () => (
          <ProCard
            title={t('dashboard.authorizedEntries')}
            data-testid="dashboard-card-core.authorized-entries"
          >
            {authorizedGroups.map((group) => (
              <div key={group.code} className="dashboard-group">
                <Typography.Text strong>
                  {renderMenuIcon(group.icon)} {translateMenuTitle(group.code, group.title)}
                </Typography.Text>
                {group.children.map(
                  (item) =>
                    isSafeInternalPath(item.path) && (
                      <Space key={item.code} size={4}>
                        <Link to={item.path}>{translateMenuTitle(item.code, item.title)}</Link>
                        <button
                          type="button"
                          className="icon-plain-button"
                          aria-label={favoriteSet.has(item.code) ? t('shell.favoriteRemove') : t('shell.favoriteAdd')}
                          aria-pressed={favoriteSet.has(item.code)}
                          data-testid={`dashboard-fav-toggle-${item.code}`}
                          onClick={() => toggleFavorite(item.code)}
                        >
                          {favoriteSet.has(item.code) ? (
                            <StarFilled style={{ color: '#faad14', fontSize: 12 }} />
                          ) : (
                            <StarOutlined style={{ fontSize: 12 }} />
                          )}
                        </button>
                      </Space>
                    ),
                )}
              </div>
            ))}

            {topLevelAuthorizedLinks.length > 0 && (
              <div className="dashboard-group">
                <Typography.Text strong>{t('dashboard.commonPages')}</Typography.Text>
                {topLevelAuthorizedLinks.map(
                  (item) =>
                    isSafeInternalPath(item.path) && (
                      <Space key={item.code} size={4}>
                        <Link to={item.path}>{translateMenuTitle(item.code, item.title)}</Link>
                        <button
                          type="button"
                          className="icon-plain-button"
                          aria-label={favoriteSet.has(item.code) ? t('shell.favoriteRemove') : t('shell.favoriteAdd')}
                          aria-pressed={favoriteSet.has(item.code)}
                          data-testid={`dashboard-fav-toggle-${item.code}`}
                          onClick={() => toggleFavorite(item.code)}
                        >
                          {favoriteSet.has(item.code) ? (
                            <StarFilled style={{ color: '#faad14', fontSize: 12 }} />
                          ) : (
                            <StarOutlined style={{ fontSize: 12 }} />
                          )}
                        </button>
                      </Space>
                    ),
                )}
              </div>
            )}

            {authorizedGroups.length === 0 && topLevelAuthorizedLinks.length === 0 && (
              <Alert showIcon type="info" title={t('dashboard.emptyGuide')} />
            )}
          </ProCard>
        ),
      },
    ];

    const savedOrder = homePreferences.cardOrder;
    if (savedOrder.length === 0) return entries;
    const rank = new Map<string, number>();
    savedOrder.forEach((key, idx) => {
      if (!rank.has(key)) rank.set(key, idx);
    });
    return [...entries].sort((a, b) => {
      const ra = rank.get(a.key);
      const rb = rank.get(b.key);
      if (ra !== undefined && rb !== undefined) return ra - rb;
      if (ra !== undefined) return -1;
      if (rb !== undefined) return 1;
      return 0;
    });
  }, [
    accessibleRoutes.length,
    authorizedGroups,
    favoriteSet,
    hasMenuPath,
    hasPermission,
    homePreferences.cardOrder,
    isModuleEnabled,
    t,
    toggleFavorite,
    topLevelAuthorizedLinks,
    translateMenuTitle,
  ]);

  const hiddenSet = useMemo(() => new Set(homePreferences.hiddenCards), [homePreferences.hiddenCards]);
  const visibleCards = useMemo(
    () => eligibleCards.filter((card) => !hiddenSet.has(card.key)),
    [eligibleCards, hiddenSet],
  );

  const moveCard = (index: number, delta: -1 | 1) => {
    const target = index + delta;
    if (target < 0 || target >= eligibleCards.length) return;
    const order = eligibleCards.map((c) => c.key);
    const [moved] = order.splice(index, 1);
    order.splice(target, 0, moved!);
    saveHomePreference({ cardOrder: order });
  };

  const reorderCards = (activeKey: string, overKey: string) => {
    const order = eligibleCards.map((c) => c.key);
    const oldIndex = order.indexOf(activeKey);
    const newIndex = order.indexOf(overKey);
    if (oldIndex < 0 || newIndex < 0 || oldIndex === newIndex) return;
    saveHomePreference({ cardOrder: arrayMove(order, oldIndex, newIndex) });
  };

  const toggleCardVisibility = (cardKey: string, visible: boolean) => {
    const next = new Set(hiddenSet);
    if (visible) {
      next.delete(cardKey);
    } else {
      next.add(cardKey);
    }
    saveHomePreference({ hiddenCards: [...next] });
  };

  return (
    <PageContainer
      title={<h1>{t('dashboard.welcome', { name: user?.displayName || user?.userName || '' })}</h1>}
      content={
        <Space size={8} wrap>
          <Avatar size="small" src={user?.avatarUrl ?? undefined}>
            {userInitial}
          </Avatar>
          <span>{user?.departmentName || t('dashboard.noDepartment')}</span>
          {(user?.roles ?? []).map((role) => (
            <Tag key={role} color="blue">
              {role}
            </Tag>
          ))}
        </Space>
      }
      extra={
        <Button
          icon={<SettingOutlined />}
          data-testid="dashboard-customize-btn"
          onClick={() => setCustomizeOpen(true)}
        >
          {t('dashboard.customizeCards')}
        </Button>
      }
    >
      <Row gutter={[24, 16]}>
        <Col xs={24} lg={16}>
          <div className="page-stack">
            {dashboardWidgets.map((Widget, index) => (
              <DeferredMount
                key={`widget-${index}`}
                fallback={
                  <ProCard>
                    <Skeleton active />
                  </ProCard>
                }
              >
                <ErrorBoundary>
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
              </DeferredMount>
            ))}

            {visibleCards.length === 0 ? (
              <Alert type="info" showIcon title={t('dashboard.allCardsHidden')} />
            ) : (
              visibleCards.map((card) => (
                <React.Fragment key={card.key}>{card.render()}</React.Fragment>
              ))
            )}
          </div>
        </Col>

        <Col xs={24} lg={8}>
          <div className="page-stack">
            <ProCard title={t('dashboard.favoritesTitle')} data-testid="dashboard-favorites-card">
              {favoriteEntries.length === 0 ? (
                <Empty
                  image={Empty.PRESENTED_IMAGE_SIMPLE}
                  description={t('dashboard.favoritesEmpty')}
                />
              ) : (
                favoriteEntries.map((item) => (
                  <div key={item.code} className="dashboard-link">
                    {renderMenuIcon(item.icon) ?? <StarFilled style={{ color: '#faad14' }} />}
                    <Link
                      to={item.path}
                      style={{ flex: 1, color: 'inherit' }}
                      data-testid={`dashboard-favorite-link-${item.code}`}
                    >
                      {item.title}
                    </Link>
                    <button
                      type="button"
                      className="icon-plain-button"
                      aria-label={t('shell.favoriteRemove')}
                      onClick={() => toggleFavorite(item.code)}
                    >
                      <StarFilled style={{ color: '#faad14' }} />
                    </button>
                  </div>
                ))
              )}
            </ProCard>

            {shortcuts.length > 0 && (
              <ProCard title={t('dashboard.shortcuts')} data-testid="dashboard-shortcuts-card">
                {shortcuts.map(({ path, name, icon }) => (
                  <Link key={path} className="dashboard-link" to={path}>
                    {icon}
                    <span>{name}</span>
                    <ArrowRightOutlined />
                  </Link>
                ))}
              </ProCard>
            )}
          </div>
        </Col>
      </Row>

      <Drawer
        open={customizeOpen}
        title={t('dashboard.customizeTitle')}
        size={380}
        onClose={() => setCustomizeOpen(false)}
        extra={
          <Button
            size="small"
            icon={<UndoOutlined />}
            onClick={() => saveHomePreference({ cardOrder: null, hiddenCards: null })}
          >
            {t('dashboard.customizeReset')}
          </Button>
        }
      >
        <Typography.Paragraph type="secondary">{t('dashboard.customizeHint')}</Typography.Paragraph>
        <SortableList
          items={eligibleCards}
          getId={(card) => card.key}
          getDragLabel={(card) => t('common.dragToReorder', { label: card.title })}
          onReorder={reorderCards}
          gap={12}
          renderRow={(card, index, dragHandle) => {
            const visible = !hiddenSet.has(card.key);
            return (
              <div
                data-testid={`customize-card-row-${card.key}`}
                style={{
                  display: 'flex',
                  alignItems: 'center',
                  justifyContent: 'space-between',
                  gap: 8,
                  padding: '8px 12px',
                  border: '1px solid rgba(128,128,128,0.2)',
                  borderRadius: 6,
                }}
              >
                <Space>
                  {dragHandle}
                  <Switch
                    size="small"
                    checked={visible}
                    aria-label={card.title}
                    onChange={(checked) => toggleCardVisibility(card.key, checked)}
                  />
                  <span>{card.title}</span>
                </Space>
                <Space size={2}>
                  <Button
                    type="text"
                    size="small"
                    icon={<ArrowUpOutlined />}
                    aria-label={t('dashboard.moveUp')}
                    disabled={index === 0}
                    onClick={() => moveCard(index, -1)}
                  />
                  <Button
                    type="text"
                    size="small"
                    icon={<ArrowDownOutlined />}
                    aria-label={t('dashboard.moveDown')}
                    disabled={index === eligibleCards.length - 1}
                    onClick={() => moveCard(index, 1)}
                  />
                </Space>
              </div>
            );
          }}
        />
      </Drawer>
    </PageContainer>
  );
};
