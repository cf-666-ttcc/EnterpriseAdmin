import React, { useEffect, useMemo, useState } from 'react';
import { ProCard } from '@ant-design/pro-components/card';
import { Alert, App as AntdApp, Button, Col, Form, Row, Select } from 'antd';
import { SaveOutlined, UndoOutlined } from '@ant-design/icons';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { ApiError } from '@/api/client';
import { useAuth } from '@/app/AuthContext';
import { useSiteBrand } from '@/app/BrandContext';
import { useLayoutSettings } from '@/app/LayoutSettingsContext';
import { THEME_COLOR_LIST } from '@/app/layoutSettings';
import { useUserPreferences } from '@/app/UserPreferencesContext';
import { isHomeRoute } from '@/app/features';
import { formatApiErrorDescription } from '@/shared/formErrors';
import {
  DATE_FORMAT_OPTIONS,
  getLocaleOptions,
  getTimezoneOptions,
  formatCurrency,
  formatDateOnly,
  formatDateTime,
  formatNumber,
} from '@/shared/format';
import { useI18n } from '@/shared/i18n';
import { profileApi } from './api';
import { profileKeys } from './queryKeys';
import type {
  PatchPreferenceGroupInput,
  PreferenceGroupDto,
  PreferenceGroupKey,
  UserPreferencesDto,
} from './types';

const FOLLOW_SYSTEM = '__FOLLOW_SYSTEM__';
const SAMPLE_TIMESTAMP = '2026-12-14T16:30:00Z';
const SAMPLE_PURE_DATE = '2026-12-15';

function normalizeColorOverride(raw: string | typeof FOLLOW_SYSTEM): string | typeof FOLLOW_SYSTEM {
  if (raw === FOLLOW_SYSTEM) return FOLLOW_SYSTEM;
  const matched = THEME_COLOR_LIST.find((c) => c.color.toLowerCase() === raw.toLowerCase());
  return matched ? matched.color : raw;
}

function fromOverride<T extends string>(group: PreferenceGroupDto | undefined, key: string): T | typeof FOLLOW_SYSTEM {
  const val = group?.overrides?.[key];
  return typeof val === 'string' ? (val as T) : FOLLOW_SYSTEM;
}

function fromBoolOverride(group: PreferenceGroupDto | undefined, key: string): 'true' | 'false' | typeof FOLLOW_SYSTEM {
  const val = group?.overrides?.[key];
  if (typeof val === 'boolean') return val ? 'true' : 'false';
  return FOLLOW_SYSTEM;
}

function toOverrideValue(val: string | undefined): string | null {
  return !val || val === FOLLOW_SYSTEM ? null : val;
}

function toBoolOverrideValue(val: string | undefined): boolean | null {
  if (!val || val === FOLLOW_SYSTEM) return null;
  return val === 'true';
}

export const ProfilePreferencesPanel: React.FC = () => {
  const { message } = AntdApp.useApp();
  const { t, translateMenuTitle } = useI18n();
  const { user, accessibleRoutes } = useAuth();
  const brand = useSiteBrand();
  const { applyRemoteSettings } = useLayoutSettings();
  const { preferences, isError: prefsError, error: prefsErrorObj, refetch: refetchPreferences } = useUserPreferences();
  const qc = useQueryClient();

  const [groupConflicts, setGroupConflicts] = useState<Partial<Record<PreferenceGroupKey, string>>>({});

  const [appearanceForm] = Form.useForm();
  const [localeForm] = Form.useForm();
  const [homeForm] = Form.useForm();
  const [notificationsForm] = Form.useForm();

  const watchedLocale = Form.useWatch('locale', localeForm) as string | undefined;
  const watchedTimezone = Form.useWatch('timezone', localeForm) as string | undefined;
  const watchedDateFormat = Form.useWatch('dateFormat', localeForm) as string | undefined;

  const appearanceGroup = preferences?.appearance;
  const localeGroup = preferences?.locale;
  const homeGroup = preferences?.home;
  const notificationsGroup = preferences?.notifications;

  useEffect(() => {
    if (!appearanceGroup) return;
    appearanceForm.setFieldsValue({
      navTheme: fromOverride(appearanceGroup, 'navTheme'),
      layout: fromOverride(appearanceGroup, 'layout'),
      colorPrimary: normalizeColorOverride(fromOverride(appearanceGroup, 'colorPrimary')),
      contentWidth: fromOverride(appearanceGroup, 'contentWidth'),
      siderCollapsed: fromBoolOverride(appearanceGroup, 'siderCollapsed'),
      tableDensity: fromOverride(appearanceGroup, 'tableDensity'),
    });
  }, [appearanceForm, appearanceGroup]);

  useEffect(() => {
    if (!localeGroup) return;
    localeForm.setFieldsValue({
      locale: fromOverride(localeGroup, 'locale'),
      timezone: fromOverride(localeGroup, 'timezone'),
      dateFormat: fromOverride(localeGroup, 'dateFormat'),
    });
  }, [localeForm, localeGroup]);

  useEffect(() => {
    if (!homeGroup) return;
    homeForm.setFieldsValue({
      defaultHomePath: fromOverride(homeGroup, 'defaultHomePath'),
    });
  }, [homeForm, homeGroup]);

  useEffect(() => {
    if (!notificationsGroup) return;
    notificationsForm.setFieldsValue({
      inAppEnabled: fromBoolOverride(notificationsGroup, 'inAppEnabled'),
    });
  }, [notificationsForm, notificationsGroup]);

  const patchGroupMutation = useMutation({
    mutationFn: ({ group, input }: { group: PreferenceGroupKey; input: PatchPreferenceGroupInput }) =>
      profileApi.patchPreferences(group, input),
    onSuccess: (updated, { group }) => {
      setGroupConflicts((prev) => {
        const next = { ...prev };
        delete next[group];
        return next;
      });
      if (user?.id) {
        qc.setQueryData<UserPreferencesDto | null>(
          [...profileKeys.preferences, user.id],
          (prev) => (prev ? { ...prev, [group]: updated } : prev),
        );
      }
      if (group === 'appearance' && user?.id) {
        applyRemoteSettings(updated.effective, updated.overrides, user.id);
      }
      message.success(t('profile.prefsSaved'));
    },
    onError: (err, { group }) => {
      if (err instanceof ApiError && err.status === 409) {
        setGroupConflicts((prev) => ({
          ...prev,
          [group]: formatApiErrorDescription(err, t('profile.prefsConflict')),
        }));
        return;
      }
      if (!(err instanceof ApiError) || !err.globalHandled) {
        message.error(formatApiErrorDescription(err, t('profile.prefsSaveFail')));
      }
    },
  });

  const handleReloadConflict = async (group: PreferenceGroupKey) => {
    setGroupConflicts((prev) => {
      const next = { ...prev };
      delete next[group];
      return next;
    });
    await refetchPreferences();
  };

  const colorOptions = useMemo(
    () =>
      THEME_COLOR_LIST.map((item) => ({
        value: item.color,
        label: `${t(item.titleKey)} (${item.color})`,
      })),
    [t],
  );

  const savedHomePath =
    typeof homeGroup?.overrides?.defaultHomePath === 'string'
      ? homeGroup.overrides.defaultHomePath
      : undefined;

  const savedHomeUnavailable =
    Boolean(savedHomePath) &&
    savedHomePath !== '/' &&
    !accessibleRoutes.some((r) => r.path === savedHomePath && isHomeRoute(r));

  const homePathOptions = useMemo(() => {
    const options = [{ value: FOLLOW_SYSTEM, label: t('profile.homeFollow') }];
    const seen = new Set<string>();
    for (const route of accessibleRoutes) {
      if (!isHomeRoute(route)) continue;
      if (seen.has(route.path)) continue;
      seen.add(route.path);
      const displayTitle = translateMenuTitle(route.code, route.title);
      options.push({ value: route.path, label: `${displayTitle} (${route.path})` });
    }
    if (!seen.has('/')) {
      options.push({ value: '/', label: `${t('shell.workbench')} (/)` });
    }
    return options;
  }, [accessibleRoutes, t, translateMenuTitle]);

  const previewLocale =
    watchedLocale && watchedLocale !== FOLLOW_SYSTEM
      ? watchedLocale
      : preferences?.siteDefaults.defaultLocale ?? brand.defaultLocale;
  const previewTimezone =
    watchedTimezone && watchedTimezone !== FOLLOW_SYSTEM
      ? watchedTimezone
      : preferences?.siteDefaults.defaultTimezone ?? brand.defaultTimezone;
  const previewDateFormat =
    watchedDateFormat && watchedDateFormat !== FOLLOW_SYSTEM
      ? watchedDateFormat
      : preferences?.siteDefaults.defaultDateFormat ?? brand.defaultDateFormat;

  const sitePrimaryColor = brand.primaryColor;

  return (
    <div className="page-stack">
      <ProCard
        title={t('profile.appearanceTitle')}
        extra={
          <Button
            size="small"
            icon={<UndoOutlined />}
            loading={
              patchGroupMutation.isPending &&
              patchGroupMutation.variables?.group === 'appearance'
            }
            onClick={() =>
              patchGroupMutation.mutate({
                group: 'appearance',
                input: {
                  rowVersion: preferences?.appearance.rowVersion ?? null,
                  resetToDefault: true,
                },
              })
            }
          >
            {t('profile.resetFollowSystem')}
          </Button>
        }
      >
        {prefsError && (
          <Alert
            type="error"
            showIcon
            style={{ marginBottom: 16 }}
            title={t('profile.prefsLoadFail')}
            description={formatApiErrorDescription(prefsErrorObj, t('profile.prefsLoadFailDesc'))}
            action={
              <Button size="small" onClick={() => void refetchPreferences()}>
                {t('common.retry')}
              </Button>
            }
          />
        )}
        {groupConflicts.appearance && (
          <Alert
            type="warning"
            showIcon
            style={{ marginBottom: 16 }}
            title={groupConflicts.appearance}
            action={
              <Button size="small" onClick={() => void handleReloadConflict('appearance')}>
                {t('common.reload')}
              </Button>
            }
          />
        )}
        <Form
          form={appearanceForm}
          layout="vertical"
          onFinish={(values) => {
            patchGroupMutation.mutate({
              group: 'appearance',
              input: {
                rowVersion: preferences?.appearance.rowVersion ?? null,
                values: {
                  navTheme: toOverrideValue(values.navTheme),
                  layout: toOverrideValue(values.layout),
                  colorPrimary: toOverrideValue(values.colorPrimary),
                  contentWidth: toOverrideValue(values.contentWidth),
                  siderCollapsed: toBoolOverrideValue(values.siderCollapsed),
                  tableDensity: toOverrideValue(values.tableDensity),
                },
              },
            });
          }}
        >
          <Row gutter={16}>
            <Col xs={24} sm={12}>
              <Form.Item label={t('profile.navTheme')} name="navTheme">
                <Select
                  options={[
                    { value: FOLLOW_SYSTEM, label: t('profile.navThemeFollow') },
                    { value: 'light', label: t('profile.navThemeLight') },
                    { value: 'realDark', label: t('profile.navThemeDark') },
                    { value: 'system', label: t('profile.navThemeSystem') },
                  ]}
                />
              </Form.Item>
            </Col>
            <Col xs={24} sm={12}>
              <Form.Item label={t('profile.layout')} name="layout">
                <Select
                  options={[
                    { value: FOLLOW_SYSTEM, label: t('profile.layoutFollow') },
                    { value: 'mix', label: t('profile.layoutMix') },
                    { value: 'side', label: t('profile.layoutSide') },
                    { value: 'top', label: t('profile.layoutTop') },
                  ]}
                />
              </Form.Item>
            </Col>
            <Col xs={24} sm={12}>
              <Form.Item label={t('profile.colorPrimary')} name="colorPrimary">
                <Select
                  options={[
                    { value: FOLLOW_SYSTEM, label: t('profile.colorFollow', { color: sitePrimaryColor }) },
                    ...colorOptions,
                  ]}
                />
              </Form.Item>
            </Col>
            <Col xs={24} sm={12}>
              <Form.Item label={t('profile.contentWidth')} name="contentWidth">
                <Select
                  options={[
                    { value: FOLLOW_SYSTEM, label: t('profile.contentWidthFollow') },
                    { value: 'Fluid', label: t('profile.contentWidthFluid') },
                    { value: 'Fixed', label: t('profile.contentWidthFixed') },
                  ]}
                />
              </Form.Item>
            </Col>
            <Col xs={24} sm={12}>
              <Form.Item label={t('profile.siderCollapsed')} name="siderCollapsed">
                <Select
                  options={[
                    { value: FOLLOW_SYSTEM, label: t('profile.siderCollapsedFollow') },
                    { value: 'false', label: t('profile.siderCollapsedExpanded') },
                    { value: 'true', label: t('profile.siderCollapsedCompact') },
                  ]}
                />
              </Form.Item>
            </Col>
            <Col xs={24} sm={12}>
              <Form.Item label={t('profile.tableDensity')} name="tableDensity">
                <Select
                  options={[
                    { value: FOLLOW_SYSTEM, label: t('profile.tableDensityFollow') },
                    { value: 'large', label: t('common.tableDensityLarge') },
                    { value: 'middle', label: t('common.tableDensityMiddle') },
                    { value: 'small', label: t('common.tableDensitySmall') },
                  ]}
                />
              </Form.Item>
            </Col>
          </Row>
          <Button
            type="primary"
            htmlType="submit"
            icon={<SaveOutlined />}
            loading={
              patchGroupMutation.isPending &&
              patchGroupMutation.variables?.group === 'appearance'
            }
          >
            {t('profile.saveAppearance')}
          </Button>
        </Form>
      </ProCard>

      <ProCard
        title={t('profile.localeTitle')}
        extra={
          <Button
            size="small"
            icon={<UndoOutlined />}
            loading={
              patchGroupMutation.isPending &&
              patchGroupMutation.variables?.group === 'locale'
            }
            onClick={() =>
              patchGroupMutation.mutate({
                group: 'locale',
                input: {
                  rowVersion: preferences?.locale.rowVersion ?? null,
                  resetToDefault: true,
                },
              })
            }
          >
            {t('profile.resetFollowSystem')}
          </Button>
        }
      >
        {groupConflicts.locale && (
          <Alert
            type="warning"
            showIcon
            style={{ marginBottom: 16 }}
            title={groupConflicts.locale}
            action={
              <Button size="small" onClick={() => void handleReloadConflict('locale')}>
                {t('common.reload')}
              </Button>
            }
          />
        )}
        <Form
          form={localeForm}
          layout="vertical"
          onFinish={(values) => {
            patchGroupMutation.mutate({
              group: 'locale',
              input: {
                rowVersion: preferences?.locale.rowVersion ?? null,
                values: {
                  locale: toOverrideValue(values.locale),
                  timezone: toOverrideValue(values.timezone),
                  dateFormat: toOverrideValue(values.dateFormat),
                },
              },
            });
          }}
        >
          <Row gutter={16}>
            <Col xs={24} sm={8}>
              <Form.Item
                label={t('profile.interfaceLocale')}
                name="locale"
                extra={t('profile.siteDefault', {
                  value: preferences?.siteDefaults.defaultLocale ?? brand.defaultLocale,
                })}
              >
                <Select
                  options={[
                    {
                      value: FOLLOW_SYSTEM,
                      label: t('profile.followSystemWithVal', {
                        value: preferences?.siteDefaults.defaultLocale ?? brand.defaultLocale,
                      }),
                    },
                    ...getLocaleOptions(t),
                  ]}
                />
              </Form.Item>
            </Col>
            <Col xs={24} sm={8}>
              <Form.Item
                label={t('profile.displayTimezone')}
                name="timezone"
                extra={t('profile.siteDefault', {
                  value: preferences?.siteDefaults.defaultTimezone ?? brand.defaultTimezone,
                })}
              >
                <Select
                  showSearch
                  options={[
                    {
                      value: FOLLOW_SYSTEM,
                      label: t('profile.followSystemWithVal', {
                        value: preferences?.siteDefaults.defaultTimezone ?? brand.defaultTimezone,
                      }),
                    },
                    ...getTimezoneOptions(t),
                  ]}
                />
              </Form.Item>
            </Col>
            <Col xs={24} sm={8}>
              <Form.Item
                label={t('profile.dateFormat')}
                name="dateFormat"
                extra={t('profile.siteDefault', {
                  value: preferences?.siteDefaults.defaultDateFormat ?? brand.defaultDateFormat,
                })}
              >
                <Select
                  options={[
                    {
                      value: FOLLOW_SYSTEM,
                      label: t('profile.followSystemWithVal', {
                        value: preferences?.siteDefaults.defaultDateFormat ?? brand.defaultDateFormat,
                      }),
                    },
                    ...DATE_FORMAT_OPTIONS,
                  ]}
                />
              </Form.Item>
            </Col>
          </Row>
          <Alert
            type="info"
            showIcon
            style={{ marginBottom: 16 }}
            title={t('profile.timePreview', {
              timezone: previewTimezone,
              sample: SAMPLE_TIMESTAMP,
              formatted: formatDateTime(SAMPLE_TIMESTAMP, undefined, {
                timezone: previewTimezone,
                dateFormat: previewDateFormat,
              }),
            })}
            description={
              <div>
                <div>
                  {t('profile.pureDatePreview', {
                    sample: SAMPLE_PURE_DATE,
                    formatted: formatDateOnly(SAMPLE_PURE_DATE, previewDateFormat),
                  })}
                </div>
                <div>
                  {t('profile.numberPreview', {
                    number: formatNumber(1234567.89, { locale: previewLocale }),
                    currency: formatCurrency('12345.60', 'CNY', { locale: previewLocale }),
                  })}
                </div>
              </div>
            }
          />
          <Button
            type="primary"
            htmlType="submit"
            icon={<SaveOutlined />}
            loading={
              patchGroupMutation.isPending &&
              patchGroupMutation.variables?.group === 'locale'
            }
          >
            {t('profile.saveLocale')}
          </Button>
        </Form>
      </ProCard>

      <Row gutter={[16, 16]}>
        <Col xs={24} md={12}>
          <ProCard
            title={t('profile.homeTitle')}
            extra={
              <Button
                size="small"
                icon={<UndoOutlined />}
                loading={
                  patchGroupMutation.isPending &&
                  patchGroupMutation.variables?.group === 'home'
                }
                onClick={() =>
                  patchGroupMutation.mutate({
                    group: 'home',
                    input: {
                      rowVersion: preferences?.home.rowVersion ?? null,
                      resetToDefault: true,
                    },
                  })
                }
              >
                {t('profile.resetDefault')}
              </Button>
            }
          >
            {groupConflicts.home && (
              <Alert
                type="warning"
                showIcon
                style={{ marginBottom: 12 }}
                title={groupConflicts.home}
                action={
                  <Button size="small" onClick={() => void handleReloadConflict('home')}>
                    {t('common.reload')}
                  </Button>
                }
              />
            )}
            {savedHomeUnavailable && savedHomePath && (
              <Alert
                type="warning"
                showIcon
                style={{ marginBottom: 12 }}
                title={t('profile.homeUnavailableWarn', { path: savedHomePath })}
              />
            )}
            <Form
              form={homeForm}
              layout="vertical"
              onFinish={(values) => {
                patchGroupMutation.mutate({
                  group: 'home',
                  input: {
                    rowVersion: preferences?.home.rowVersion ?? null,
                    values: {
                      defaultHomePath: toOverrideValue(values.defaultHomePath),
                    },
                  },
                });
              }}
            >
              <Form.Item label={t('profile.homeField')} name="defaultHomePath">
                <Select options={homePathOptions} />
              </Form.Item>
              <Button
                type="primary"
                htmlType="submit"
                icon={<SaveOutlined />}
                loading={
                  patchGroupMutation.isPending &&
                  patchGroupMutation.variables?.group === 'home'
                }
              >
                {t('profile.saveHome')}
              </Button>
            </Form>
          </ProCard>
        </Col>

        <Col xs={24} md={12}>
          <ProCard
            title={t('profile.notificationsTitle')}
            extra={
              <Button
                size="small"
                icon={<UndoOutlined />}
                loading={
                  patchGroupMutation.isPending &&
                  patchGroupMutation.variables?.group === 'notifications'
                }
                onClick={() =>
                  patchGroupMutation.mutate({
                    group: 'notifications',
                    input: {
                      rowVersion: preferences?.notifications.rowVersion ?? null,
                      resetToDefault: true,
                    },
                  })
                }
              >
                {t('profile.resetDefault')}
              </Button>
            }
          >
            {groupConflicts.notifications && (
              <Alert
                type="warning"
                showIcon
                style={{ marginBottom: 12 }}
                title={groupConflicts.notifications}
                action={
                  <Button size="small" onClick={() => void handleReloadConflict('notifications')}>
                    {t('common.reload')}
                  </Button>
                }
              />
            )}
            <Form
              form={notificationsForm}
              layout="vertical"
              onFinish={(values) => {
                patchGroupMutation.mutate({
                  group: 'notifications',
                  input: {
                    rowVersion: preferences?.notifications.rowVersion ?? null,
                    values: {
                      inAppEnabled: toBoolOverrideValue(values.inAppEnabled),
                    },
                  },
                });
              }}
            >
              <Form.Item label={t('profile.inAppReminder')} name="inAppEnabled">
                <Select
                  options={[
                    { value: FOLLOW_SYSTEM, label: t('profile.inAppFollow') },
                    { value: 'true', label: t('profile.inAppOn') },
                    { value: 'false', label: t('profile.inAppOff') },
                  ]}
                />
              </Form.Item>
              <Button
                type="primary"
                htmlType="submit"
                icon={<SaveOutlined />}
                loading={
                  patchGroupMutation.isPending &&
                  patchGroupMutation.variables?.group === 'notifications'
                }
              >
                {t('profile.saveNotifications')}
              </Button>
            </Form>
          </ProCard>
        </Col>
      </Row>
    </div>
  );
};
