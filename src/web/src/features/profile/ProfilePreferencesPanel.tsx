import React, { useEffect, useMemo, useState } from 'react';
import { ProCard } from '@ant-design/pro-components/card';
import { Alert, App as AntdApp, Button, Col, Form, Row, Select } from 'antd';
import { SaveOutlined, UndoOutlined } from '@ant-design/icons';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { ApiError } from '@/api/client';
import { useAuth } from '@/app/AuthContext';
import { useLayoutSettings } from '@/app/LayoutSettingsContext';
import { THEME_COLOR_LIST } from '@/app/layoutSettings';
import { useUserPreferences } from '@/app/UserPreferencesContext';
import { isHomeRoute } from '@/app/features';
import { formatApiErrorDescription } from '@/shared/formErrors';
import {
  DATE_FORMAT_OPTIONS,
  LOCALE_OPTIONS,
  TIMEZONE_OPTIONS,
  formatDateTime,
} from '@/shared/format';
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

const COLOR_OPTIONS = THEME_COLOR_LIST.map((item) => ({
  value: item.color,
  label: `${item.title} (${item.color})`,
}));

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
  const { user, accessibleRoutes } = useAuth();
  const { applyRemoteSettings } = useLayoutSettings();
  const { preferences, isError: prefsError, error: prefsErrorObj, refetch: refetchPreferences } = useUserPreferences();
  const qc = useQueryClient();

  const [groupConflicts, setGroupConflicts] = useState<Partial<Record<PreferenceGroupKey, string>>>({});

  const [appearanceForm] = Form.useForm();
  const [localeForm] = Form.useForm();
  const [homeForm] = Form.useForm();
  const [notificationsForm] = Form.useForm();

  const watchedTimezone = Form.useWatch('timezone', localeForm) as string | undefined;
  const watchedDateFormat = Form.useWatch('dateFormat', localeForm) as string | undefined;

  // Synchronize each preference form independently so saving one group never wipes unsaved drafts in other groups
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
      if (group === 'appearance') {
        applyRemoteSettings(updated.effective);
      }
      message.success('偏好设置已保存');
    },
    onError: (err, { group }) => {
      if (err instanceof ApiError && err.status === 409) {
        setGroupConflicts((prev) => ({
          ...prev,
          [group]: formatApiErrorDescription(err, '偏好已在其他会话被修改，请重新加载'),
        }));
        return;
      }
      if (!(err instanceof ApiError) || !err.globalHandled) {
        message.error(formatApiErrorDescription(err, '偏好设置保存失败'));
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

  const homePathOptions = useMemo(() => {
    const options = [{ value: FOLLOW_SYSTEM, label: '跟随系统（工作台 /）' }];
    const seen = new Set<string>();
    for (const route of accessibleRoutes) {
      if (!isHomeRoute(route)) continue;
      if (seen.has(route.path)) continue;
      seen.add(route.path);
      options.push({ value: route.path, label: `${route.title} (${route.path})` });
    }
    if (!seen.has('/')) {
      options.push({ value: '/', label: '工作台 (/)' });
    }
    return options;
  }, [accessibleRoutes]);

  const previewTimezone =
    watchedTimezone && watchedTimezone !== FOLLOW_SYSTEM
      ? watchedTimezone
      : preferences?.siteDefaults.defaultTimezone ?? 'Asia/Shanghai';
  const previewDateFormat =
    watchedDateFormat && watchedDateFormat !== FOLLOW_SYSTEM
      ? watchedDateFormat
      : preferences?.siteDefaults.defaultDateFormat ?? 'YYYY-MM-DD';

  return (
    <div className="page-stack">
      <ProCard
        title="外观偏好"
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
            恢复跟随系统
          </Button>
        }
      >
        {prefsError && (
          <Alert
            type="error"
            showIcon
            style={{ marginBottom: 16 }}
            title="个人偏好加载失败"
            description={formatApiErrorDescription(prefsErrorObj, '无法读取服务器偏好设置，请重试后再保存')}
            action={
              <Button size="small" onClick={() => void refetchPreferences()}>
                重试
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
                重新加载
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
                },
              },
            });
          }}
        >
          <Row gutter={16}>
            <Col xs={24} sm={12}>
              <Form.Item label="主题模式" name="navTheme">
                <Select
                  options={[
                    { value: FOLLOW_SYSTEM, label: '跟随系统（浅色）' },
                    { value: 'light', label: '浅色主题' },
                    { value: 'realDark', label: '暗色主题' },
                  ]}
                />
              </Form.Item>
            </Col>
            <Col xs={24} sm={12}>
              <Form.Item label="导航布局" name="layout">
                <Select
                  options={[
                    { value: FOLLOW_SYSTEM, label: '跟随系统（混合布局）' },
                    { value: 'mix', label: '混合布局' },
                    { value: 'side', label: '侧边菜单' },
                    { value: 'top', label: '顶部菜单' },
                  ]}
                />
              </Form.Item>
            </Col>
            <Col xs={24} sm={12}>
              <Form.Item label="主题色" name="colorPrimary">
                <Select
                  options={[
                    { value: FOLLOW_SYSTEM, label: '跟随系统（#1890ff）' },
                    ...COLOR_OPTIONS,
                  ]}
                />
              </Form.Item>
            </Col>
            <Col xs={24} sm={12}>
              <Form.Item label="内容区宽度" name="contentWidth">
                <Select
                  options={[
                    { value: FOLLOW_SYSTEM, label: '跟随系统（流式）' },
                    { value: 'Fluid', label: '流式 (Fluid)' },
                    { value: 'Fixed', label: '定宽 (Fixed)' },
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
            保存外观偏好
          </Button>
        </Form>
      </ProCard>

      <ProCard
        title="语言与时间"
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
            恢复跟随系统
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
                重新加载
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
                label="界面语言"
                name="locale"
                extra={`站点默认：${preferences?.siteDefaults.defaultLocale ?? 'zh-CN'}`}
              >
                <Select
                  options={[
                    {
                      value: FOLLOW_SYSTEM,
                      label: `跟随系统 (${preferences?.siteDefaults.defaultLocale ?? 'zh-CN'})`,
                    },
                    ...LOCALE_OPTIONS,
                  ]}
                />
              </Form.Item>
            </Col>
            <Col xs={24} sm={8}>
              <Form.Item
                label="显示时区"
                name="timezone"
                extra={`站点默认：${preferences?.siteDefaults.defaultTimezone ?? 'Asia/Shanghai'}`}
              >
                <Select
                  showSearch
                  options={[
                    {
                      value: FOLLOW_SYSTEM,
                      label: `跟随系统 (${preferences?.siteDefaults.defaultTimezone ?? 'Asia/Shanghai'})`,
                    },
                    ...TIMEZONE_OPTIONS,
                  ]}
                />
              </Form.Item>
            </Col>
            <Col xs={24} sm={8}>
              <Form.Item
                label="日期格式"
                name="dateFormat"
                extra={`站点默认：${preferences?.siteDefaults.defaultDateFormat ?? 'YYYY-MM-DD'}`}
              >
                <Select
                  options={[
                    {
                      value: FOLLOW_SYSTEM,
                      label: `跟随系统 (${preferences?.siteDefaults.defaultDateFormat ?? 'YYYY-MM-DD'})`,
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
            title={`时间显示预览（${previewTimezone}）：${SAMPLE_TIMESTAMP} → ${formatDateTime(SAMPLE_TIMESTAMP, undefined, { timezone: previewTimezone, dateFormat: previewDateFormat })}`}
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
            保存语言与时间
          </Button>
        </Form>
      </ProCard>

      <Row gutter={[16, 16]}>
        <Col xs={24} md={12}>
          <ProCard
            title="默认首页"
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
                恢复默认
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
                    重新加载
                  </Button>
                }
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
              <Form.Item label="登录后默认进入" name="defaultHomePath">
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
                保存首页偏好
              </Button>
            </Form>
          </ProCard>
        </Col>

        <Col xs={24} md={12}>
          <ProCard
            title="消息订阅"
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
                恢复默认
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
                    重新加载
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
              <Form.Item label="站内通知提醒" name="inAppEnabled">
                <Select
                  options={[
                    { value: FOLLOW_SYSTEM, label: '跟随系统（开启）' },
                    { value: 'true', label: '开启' },
                    { value: 'false', label: '关闭' },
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
                保存消息偏好
              </Button>
            </Form>
          </ProCard>
        </Col>
      </Row>
    </div>
  );
};
