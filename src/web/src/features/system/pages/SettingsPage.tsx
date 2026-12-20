import { PageContainer } from '@ant-design/pro-components/layout';
import React, { useEffect, useMemo, useRef, useState } from 'react';
import {
  Alert,
  App as AntdApp,
  Button,
  Card,
  ColorPicker,
  Drawer,
  Empty,
  Form,
  Input,
  InputNumber,
  Modal,
  Select,
  Skeleton,
  Space,
  Switch,
  Table,
  Tabs,
  Tag,
  Typography,
  type TableColumnsType,
} from 'antd';
import {
  DeleteOutlined,
  DiffOutlined,
  ExperimentOutlined,
  HistoryOutlined,
  ReloadOutlined,
  RollbackOutlined,
  SaveOutlined,
  ScheduleOutlined,
  UndoOutlined,
  UploadOutlined,
} from '@ant-design/icons';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useNavigate } from 'react-router-dom';
import { ApiError } from '@/api/client';
import { useAuthAccess } from '@/app/providers/AuthContext';
import { brandKeys, useSiteBrand } from '@/app/providers/BrandContext';
import { useDisplayFormat } from '@/app/providers/UserPreferencesContext';
import { profileKeys } from '@/features/profile/api/queryKeys';
import { type ChangeDiffItem } from '@/shared/components/ChangeDiff';
import {
  DATE_FORMAT_OPTIONS,
  getLocaleOptions,
  getTimezoneOptions,
} from '@/shared/utils/format';
import { applyApiFormError } from '@/shared/utils/formErrors';
import { useDirtyGuard } from '@/shared/hooks/useDirtyGuard';
import { hasTranslation, useI18n } from '@/shared/i18n';
import { systemApi } from '../api';
import {
  SettingRestoreModal,
  SettingRevisionDiffModal,
  SettingSaveConfirmModal,
} from '../components/SettingsModals';
import { BUTTON_CODES } from '../constants/buttonCodes';
import { settingsKeys } from '../api/queryKeys';
import type {
  GroupedSettingItemDto,
  RetentionPreviewDto,
  RetentionTablePreviewDto,
  SettingGroupDto,
  SettingRevisionDto,
} from '../types';


const BRAND_COLOR_PRESETS = ['#1890ff', '#1677ff', '#00b96b', '#722ed1', '#fa541c', '#13c2c2', '#2f54eb'];
const MAX_LOGO_BYTES = 2 * 1024 * 1024;
const ALLOWED_LOGO_TYPES = new Set([
  'image/png',
  'image/jpeg',
  'image/webp',
  'image/svg+xml',
]);

type SettingFormValue = string | number | boolean | null | undefined;

function toFormValue(item: GroupedSettingItemDto): SettingFormValue {
  if (item.valueType === 'integer') {
    const parsed = Number(item.value);
    return Number.isFinite(parsed) ? parsed : item.value;
  }
  if (item.valueType === 'boolean') {
    return item.value === 'true';
  }
  return item.value ?? '';
}

function toWireString(item: GroupedSettingItemDto, raw: SettingFormValue): string | null {
  if (item.valueType === 'boolean') {
    return raw ? 'true' : 'false';
  }
  if (raw === null || raw === undefined) return item.key === 'SiteLogoFileId' ? null : '';
  const trimmed = String(raw).trim();
  if (item.key === 'SiteLogoFileId' && trimmed === '') {
    return null;
  }
  return trimmed;
}

function normalizeForCompare(val: string | null | undefined): string {
  return (val ?? '').trim();
}

export const SettingsPage: React.FC = () => {
  const { message, modal } = AntdApp.useApp();
  const { t } = useI18n();
  const navigate = useNavigate();
  const settingOptions: Record<string, { value: string; label: string }[]> = {
    DefaultLocale: getLocaleOptions(t),
    DefaultTimezone: getTimezoneOptions(t),
    DefaultDateFormat: DATE_FORMAT_OPTIONS,
    SiteBannerLevel: [
      { value: 'info', label: t('system.bannerLevelInfo') },
      { value: 'warning', label: t('system.bannerLevelWarning') },
      { value: 'error', label: t('system.bannerLevelError') },
    ],
  };
  const { hasPermission, hasButton, isModuleEnabled } = useAuthAccess();
  const { logoUrl: activeBrandLogoUrl, hasCustomLogo, refreshBrand } = useSiteBrand();
  const { formatDateTime } = useDisplayFormat();
  const qc = useQueryClient();

  const canSave = hasPermission('settings.manage') && hasButton(BUTTON_CODES.SETTINGS_SAVE);
  const filesModuleEnabled = isModuleEnabled('files');

  const [form] = Form.useForm<Record<string, SettingFormValue>>();

  const [activeGroupKey, setActiveGroupKey] = useState<string>('brand');
  const [isDirty, setIsDirty] = useState(false);
  const [conflictGroupKey, setConflictGroupKey] = useState<string | null>(null);
  const [conflictDetail, setConflictDetail] = useState<string | null>(null);

  // Brand logo staging
  const logoInputRef = useRef<HTMLInputElement | null>(null);
  const [stagedLogoPreview, setStagedLogoPreview] = useState<string | null>(null);

  // Pre-save diff modal state
  const [pendingSave, setPendingSave] = useState<{
    group: SettingGroupDto;
    values: Record<string, string | null>;
    diffItems: ChangeDiffItem[];
  } | null>(null);

  // History drawer & modals
  const [historyOpen, setHistoryOpen] = useState(false);
  const [historyGroupFilter, setHistoryGroupFilter] = useState<string | undefined>(undefined);
  const [historyPage, setHistoryPage] = useState(1);
  const [historyPageSize, setHistoryPageSize] = useState(20);
  const [viewingRevision, setViewingRevision] = useState<SettingRevisionDto | null>(null);
  const [restoreTarget, setRestoreTarget] = useState<{
    revision: SettingRevisionDto;
    currentGroup: SettingGroupDto;
    diffItems: ChangeDiffItem[];
  } | null>(null);
  const [retentionPreview, setRetentionPreview] = useState<RetentionPreviewDto | null>(null);

  useDirtyGuard(isDirty);

  useEffect(() => {
    return () => {
      if (stagedLogoPreview) {
        URL.revokeObjectURL(stagedLogoPreview);
      }
    };
  }, [stagedLogoPreview]);

  const groupsQuery = useQuery({
    queryKey: settingsKeys.groups,
    queryFn: ({ signal }) => systemApi.getSettingGroups(signal),
  });

  const groups = useMemo(() => (groupsQuery.data ?? []).map((group) => ({
    ...group,
    items: group.items.map((item) => {
      const prefix = `system.setting.${item.key}`;
      if (!hasTranslation(`${prefix}.displayName`)) return item;
      return {
        ...item,
        displayName: t(`${prefix}.displayName`),
        description: t(`${prefix}.description`),
        allowedRange: t(`${prefix}.allowedRange`),
        effectiveTiming: t(`${prefix}.effectiveTiming`),
      };
    }),
  })), [groupsQuery.data, t]);
  const activeGroup = useMemo(
    () => groups.find((g) => g.group === activeGroupKey) ?? groups[0],
    [activeGroupKey, groups],
  );

  const labelByKey = useMemo(() => {
    const map = new Map<string, string>();
    for (const group of groups) {
      for (const item of group.items) {
        map.set(item.key, item.displayName ? `${item.displayName} (${item.key})` : item.key);
      }
    }
    return map;
  }, [groups]);

  const labelDiffItem = (item: ChangeDiffItem) => ({ ...item, label: labelByKey.get(item.key) ?? item.key });

  const [syncedGroupSig, setSyncedGroupSig] = useState<string>('');
  const currentGroupSig = activeGroup ? `${activeGroup.group}:${activeGroup.versionNumber}` : '';
  useEffect(() => {
    if (
      !activeGroup ||
      conflictGroupKey === activeGroup.group ||
      currentGroupSig === syncedGroupSig
    ) {
      return;
    }
    let active = true;
    queueMicrotask(() => {
      if (!active) return;
      setSyncedGroupSig(currentGroupSig);
      setIsDirty(false);
      setStagedLogoPreview(null);
    });
    return () => {
      active = false;
    };
  }, [activeGroup, conflictGroupKey, currentGroupSig, syncedGroupSig]);

  const syncFormValuesFromGroup = (group: SettingGroupDto) => {
    const initial: Record<string, SettingFormValue> = {};
    for (const item of group.items) {
      initial[item.key] = toFormValue(item);
    }
    form.resetFields();
    form.setFieldsValue(initial);
  };

  useEffect(() => {
    if (!activeGroup) return;
    // Never clobber preserved user edits while a conflict banner is active for this group
    if (conflictGroupKey === activeGroup.group) return;
    syncFormValuesFromGroup(activeGroup);
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [activeGroup?.group, activeGroup?.versionNumber]);

  const historyQuery = useQuery({
    queryKey: settingsKeys.history(historyGroupFilter, historyPage, historyPageSize),
    queryFn: ({ signal }) =>
      systemApi.getSettingHistory(
        { group: historyGroupFilter, page: historyPage, pageSize: historyPageSize },
        signal,
      ),
    enabled: historyOpen,
  });

  const clientIpQuery = useQuery({
    queryKey: ['settings', 'client-ip'],
    queryFn: ({ signal }) => systemApi.getClientIp(signal),
    enabled: activeGroup?.group === 'security',
  });

  const retentionPreviewMutation = useMutation({
    mutationFn: () => systemApi.previewRetention(),
    onSuccess: (data) => {
      setRetentionPreview(data);
    },
  });

  const uploadLogoMutation = useMutation({
    mutationFn: async (file: File) => ({
      uploaded: await systemApi.uploadBrandLogo(file),
      file,
    }),
    onSuccess: ({ uploaded, file }) => {
      form.setFieldValue('SiteLogoFileId', uploaded.id);
      setStagedLogoPreview(URL.createObjectURL(file));
      setIsDirty(true);
      message.info(t('system.settingsLogoStaged'));
    },
  });

  const invalidateAfterSettingsWrite = async () => {
    await Promise.all([
      qc.invalidateQueries({ queryKey: settingsKeys.all }),
      qc.invalidateQueries({ queryKey: brandKeys.public }),
      qc.invalidateQueries({ queryKey: profileKeys.preferences }),
      refreshBrand(),
    ]);
  };

  const saveGroupMutation = useMutation({
    mutationFn: async ({
      group,
      values,
      reason,
    }: {
      group: SettingGroupDto;
      values: Record<string, string | null>;
      reason: string;
    }) =>
      systemApi.patchSettingGroup(group.group, {
        expectedVersion: group.versionNumber,
        reason: reason.trim(),
        values,
      }),
    onSuccess: async () => {
      message.success(t('system.settingsSaved'));
      setPendingSave(null);
      setConflictGroupKey(null);
      setConflictDetail(null);
      setIsDirty(false);
      setStagedLogoPreview(null);
      await invalidateAfterSettingsWrite();
    },
    onError: (err, variables) => {
      setPendingSave(null);
      if (err instanceof ApiError && err.status === 409) {
        // Preserve unsaved form edits on 409 conflict
        setConflictGroupKey(variables.group.group);
        setConflictDetail(err.localizedMessage || t('system.settingsConflictDesc'));
        return;
      }
      const fieldAlias: Record<string, string> = {};
      for (const item of variables.group.items) {
        fieldAlias[`values.${item.key}`] = item.key;
        fieldAlias[`values.${item.key.charAt(0).toLowerCase()}${item.key.slice(1)}`] = item.key;
        fieldAlias[item.key.charAt(0).toLowerCase() + item.key.slice(1)] = item.key;
      }
      applyApiFormError(form, err, {
        validFields: new Set(variables.group.items.map((item) => item.key)),
        fieldAlias,
        fallbackMessage: t('system.settingsSaveFailed'),
      });
    },
  });

  const restoreMutation = useMutation({
    mutationFn: async ({
      revision,
      expectedVersion,
      reason,
    }: {
      revision: SettingRevisionDto;
      expectedVersion: number;
      reason: string;
    }) =>
      systemApi.restoreSettingRevision(revision.id, {
        expectedVersion,
        reason: reason.trim(),
      }),
    onSuccess: async () => {
      message.success(t('system.settingsRestoreSuccess'));
      setRestoreTarget(null);
      setConflictGroupKey(null);
      setConflictDetail(null);
      await invalidateAfterSettingsWrite();
    },
  });

  const getGroupLabel = (groupKey: string, fallback?: string | null) => {
    const key = `system.settingsGroup.${groupKey}`;
    return hasTranslation(key) ? t(key) : fallback || groupKey;
  };

  const handlePrepareSave = (formValues: Record<string, SettingFormValue>) => {
    if (!activeGroup) return;
    const changedValues: Record<string, string | null> = {};
    const diffItems: ChangeDiffItem[] = [];

    for (const item of activeGroup.items) {
      const nextWire = toWireString(item, formValues[item.key]);
      if (normalizeForCompare(nextWire) !== normalizeForCompare(item.value)) {
        changedValues[item.key] = nextWire;
        diffItems.push({
          key: item.key,
          before: item.value || '',
          after: nextWire ?? '',
        });
      }
    }

    if (diffItems.length === 0) {
      message.info(t('system.settingsNoChanges'));
      return;
    }

    const nextPending = {
      group: activeGroup,
      values: changedValues,
      diffItems,
    };

    const enablingMaintenance =
      activeGroup.group === 'maintenance' &&
      changedValues.MaintenanceModeEnabled === 'true';

    if (enablingMaintenance) {
      modal.confirm({
        title: t('system.maintenanceConfirmTitle'),
        content: t('system.maintenanceConfirmDesc'),
        okText: t('common.confirm'),
        cancelText: t('common.cancel'),
        okButtonProps: { danger: true },
        onOk: () => setPendingSave(nextPending),
      });
      return;
    }

    setPendingSave(nextPending);
  };

  const handleReloadConflict = async () => {
    setConflictGroupKey(null);
    setConflictDetail(null);
    setIsDirty(false);
    setStagedLogoPreview(null);
    const result = await groupsQuery.refetch();
    const freshGroup = result.data?.find((g) => g.group === activeGroup?.group);
    if (freshGroup) {
      syncFormValuesFromGroup(freshGroup);
    }
  };

  const handleSelectLogoFile = (event: React.ChangeEvent<HTMLInputElement>) => {
    const file = event.target.files?.[0];
    event.target.value = '';
    if (!file) return;
    if (!ALLOWED_LOGO_TYPES.has(file.type) || file.size > MAX_LOGO_BYTES) {
      message.error(t('system.settingsLogoUnsupported'));
      return;
    }
    uploadLogoMutation.mutate(file);
  };

  const openRestoreModal = (revision: SettingRevisionDto) => {
    const currentGroup = groups.find((g) => g.group === revision.group);
    if (!currentGroup) return;
    const diffItems: ChangeDiffItem[] = [];
    for (const item of currentGroup.items) {
      const targetVal = revision.values?.[item.key] ?? '';
      if (normalizeForCompare(targetVal) !== normalizeForCompare(item.value)) {
        diffItems.push({
          key: item.key,
          before: item.value || '',
          after: targetVal ?? '',
        });
      }
    }
    if (diffItems.length === 0) {
      message.info(t('system.settingsRestoreNoDiff'));
      return;
    }
    setRestoreTarget({ revision, currentGroup, diffItems });
  };

  const watchedLogoValue = Form.useWatch('SiteLogoFileId', form);
  const watchedColorValue = Form.useWatch('BrandPrimaryColor', form);

  const renderSettingControl = (item: GroupedSettingItemDto) => {
    const presetOptions = settingOptions[item.key];
    if (presetOptions) {
      const options =
        item.value && !presetOptions.some((opt) => opt.value === item.value)
          ? [{ value: item.value, label: item.value }, ...presetOptions]
          : presetOptions;
      return (
        <Select
          disabled={!canSave}
          showSearch={item.key === 'DefaultTimezone'}
          options={options}
          data-testid={`setting-input-${item.key}`}
        />
      );
    }

    if (item.key === 'BrandPrimaryColor') {
      const colorVal = typeof watchedColorValue === 'string' && watchedColorValue
        ? watchedColorValue
        : item.value || item.defaultValue || '#1890ff';
      return (
        <Space wrap align="center">
          <ColorPicker
            disabled={!canSave}
            value={colorVal}
            presets={[{ label: t('system.settingsGroup.brand'), colors: BRAND_COLOR_PRESETS }]}
            onChange={(_, hex) => {
              form.setFieldValue('BrandPrimaryColor', hex);
              setIsDirty(true);
            }}
          />
          <Input
            disabled={!canSave}
            value={typeof watchedColorValue === 'string' ? watchedColorValue : ''}
            onChange={(e) => {
              form.setFieldValue('BrandPrimaryColor', e.target.value);
              setIsDirty(true);
            }}
            style={{ width: 140 }}
            placeholder="#1890ff"
            data-testid="setting-input-BrandPrimaryColor"
          />
        </Space>
      );
    }

    if (item.key === 'SiteLogoFileId') {
      const currentVal = typeof watchedLogoValue === 'string' ? watchedLogoValue : '';
      const previewSrc = stagedLogoPreview
        ? stagedLogoPreview
        : currentVal
          ? hasCustomLogo
            ? activeBrandLogoUrl
            : systemApi.brandLogoUrl(activeGroup?.versionNumber)
          : '/brand.svg';

      return (
        <Space orientation="vertical" size={8} style={{ width: '100%' }}>
          <Space align="center" size={16} wrap>
            <img
              src={previewSrc}
              alt={t('system.settingsLogoPreviewAlt')}
              style={{
                width: 48,
                height: 48,
                objectFit: 'contain',
                borderRadius: 6,
                border: '1px solid rgba(128,128,128,0.25)',
                padding: 4,
              }}
            />
            <input
              ref={logoInputRef}
              type="file"
              accept="image/png,image/jpeg,image/webp,image/svg+xml"
              aria-label={t('system.settingsLogoUpload')}
              style={{ display: 'none' }}
              onChange={handleSelectLogoFile}
            />
            <Space wrap>
              <Button
                icon={<UploadOutlined />}
                disabled={!canSave || !filesModuleEnabled}
                loading={uploadLogoMutation.isPending}
                onClick={() => logoInputRef.current?.click()}
                data-testid="settings-logo-upload-btn"
              >
                {t('system.settingsLogoUpload')}
              </Button>
              {currentVal && (
                <Button
                  icon={<DeleteOutlined />}
                  disabled={!canSave}
                  onClick={() => {
                    form.setFieldValue('SiteLogoFileId', '');
                    setStagedLogoPreview(null);
                    setIsDirty(true);
                  }}
                  data-testid="settings-logo-reset-btn"
                >
                  {t('system.settingsLogoReset')}
                </Button>
              )}
            </Space>
          </Space>
          {!filesModuleEnabled && (
            <Typography.Text type="secondary" style={{ fontSize: 12 }}>
              {t('system.settingsLogoStorageDisabled')}
            </Typography.Text>
          )}
          <Input type="hidden" />
        </Space>
      );
    }

    if (item.valueType === 'boolean') {
      return <Switch disabled={!canSave} data-testid={`setting-input-${item.key}`} />;
    }

    if (item.valueType === 'integer') {
      return (
        <InputNumber
          disabled={!canSave}
          style={{ width: '100%' }}
          precision={0}
          data-testid={`setting-input-${item.key}`}
        />
      );
    }

    return <Input disabled={!canSave} data-testid={`setting-input-${item.key}`} />;
  };

  const historyColumns = useMemo<TableColumnsType<SettingRevisionDto>>(
    () => [
      {
        title: t('system.settingsHistoryColVersion'),
        dataIndex: 'versionNumber',
        key: 'versionNumber',
        width: 110,
        render: (ver: number, rev) => (
          <Space size={4}>
            <Tag color="blue">v{ver}</Tag>
            {rev.restoredFromRevisionId && (
              <Tag color="purple">{t('system.settingsHistoryRestoredTag')}</Tag>
            )}
          </Space>
        ),
      },
      {
        title: t('system.settingsHistoryColGroup'),
        dataIndex: 'group',
        key: 'group',
        width: 130,
        render: (grp: string) => <Tag>{getGroupLabel(grp)}</Tag>,
      },
      {
        title: t('system.settingsHistoryColActor'),
        dataIndex: 'actorName',
        key: 'actorName',
        width: 120,
      },
      {
        title: t('system.settingsHistoryColReason'),
        dataIndex: 'reason',
        key: 'reason',
        width: 200,
        ellipsis: true,
      },
      {
        title: t('system.settingsHistoryColTime'),
        dataIndex: 'createdAtUtc',
        key: 'createdAtUtc',
        width: 170,
        render: (utc: string) => formatDateTime(utc),
      },
      {
        title: t('common.actions'),
        key: 'actions',
        fixed: 'right',
        render: (_, rev) => (
          <Space className="table-row-actions" size={2}>
            <Button
              type="link"
              size="small"
              icon={<DiffOutlined />}
              data-testid={`settings-history-diff-${rev.id}`}
              onClick={() => setViewingRevision(rev)}
            >
              {t('system.settingsHistoryViewDiff')}
            </Button>
            {canSave && (
              <Button
                type="link"
                size="small"
                icon={<RollbackOutlined />}
                data-testid={`settings-restore-btn-${rev.id}`}
                onClick={() => openRestoreModal(rev)}
              >
                {t('system.settingsHistoryRestore')}
              </Button>
            )}
          </Space>
        ),
      },
    ],
    // eslint-disable-next-line react-hooks/exhaustive-deps
    [canSave, formatDateTime, groups, t],
  );

  const isActiveGroupConflicted = Boolean(activeGroup && conflictGroupKey === activeGroup.group);

  return (
    <PageContainer
      title={<h1>{t('system.settingsTitle')}</h1>}
      content={t('system.settingsSubtitle')}
      extra={
        <Space wrap>
          <Button
            icon={<HistoryOutlined />}
            data-testid="settings-history-btn"
            onClick={() => {
              setHistoryGroupFilter(activeGroup?.group);
              setHistoryPage(1);
              setHistoryOpen(true);
            }}
          >
            {t('system.settingsHistory')}
          </Button>
          <Button
            icon={<ReloadOutlined />}
            onClick={() => void groupsQuery.refetch()}
            loading={groupsQuery.isFetching}
          >
            {t('common.refresh')}
          </Button>
        </Space>
      }
    >
      <div className="page-stack" data-testid="settings-page">
        <Card>
          {groupsQuery.isLoading ? (
            <Skeleton active paragraph={{ rows: 6 }} />
          ) : groups.length === 0 ? (
            <Empty />
          ) : (
            <>
              <Tabs
                activeKey={activeGroup?.group}
                onChange={(nextKey) => {
                  setActiveGroupKey(nextKey);
                }}
                items={groups.map((grp) => ({
                  key: grp.group,
                  label: (
                    <Space size={6} data-testid={`settings-tab-${grp.group}`}>
                      <span>{getGroupLabel(grp.group, grp.displayName)}</span>
                      <Tag style={{ marginInlineEnd: 0 }}>
                        {t('system.settingsVersion', { version: grp.versionNumber })}
                      </Tag>
                    </Space>
                  ),
                }))}
              />

              {activeGroup && (
                <Form<Record<string, SettingFormValue>>
                  form={form}
                  layout="vertical"
                  style={{ maxWidth: 740 }}
                  onValuesChange={() => setIsDirty(true)}
                  onFinish={handlePrepareSave}
                >
                  {isActiveGroupConflicted && (
                    <Alert
                      type="warning"
                      showIcon
                      style={{ marginBottom: 16 }}
                      data-testid="settings-conflict-alert"
                      title={t('system.settingsConflictTitle')}
                      description={conflictDetail || t('system.settingsConflictDesc')}
                      action={
                        <Button
                          size="small"
                          type="primary"
                          data-testid="settings-conflict-reload-btn"
                          onClick={() => void handleReloadConflict()}
                        >
                          {t('system.settingsReloadLatest')}
                        </Button>
                      }
                    />
                  )}

                  {activeGroup.group === 'security' && (
                    <Alert
                      type="info"
                      showIcon
                      style={{ marginBottom: 16 }}
                      title={t('system.securityClientIpBanner', {
                        ip: clientIpQuery.data?.clientIp || t('system.securityClientIpUnknown'),
                      })}
                      description={t('system.securityClientIpHint')}
                    />
                  )}

                  {activeGroup.items.map((item) => {
                    const isOptional =
                      item.key === 'SiteLogoFileId' ||
                      item.key === 'MaintenanceAllowIps' ||
                      item.key === 'SiteBannerMessage' ||
                      item.key === 'AdminIpAllowlist' ||
                      item.valueType === 'boolean';
                    const hasSelect = Boolean(settingOptions[item.key]);
                    const extraMeta = [
                      item.description,
                      t('system.settingsDefaultLabel', { value: item.defaultValue || t('common.none') }),
                      item.allowedRange
                        ? t('system.settingsRangeLabel', { range: item.allowedRange })
                        : null,
                      item.effectiveTiming
                        ? t('system.settingsTimingLabel', { timing: item.effectiveTiming })
                        : null,
                      item.updatedAtUtc
                        ? t('system.settingsUpdatedLabel', { time: formatDateTime(item.updatedAtUtc) })
                        : null,
                    ]
                      .filter(Boolean)
                      .join(' · ');

                    return (
                      <Form.Item
                        key={item.key}
                        name={item.key}
                        valuePropName={item.valueType === 'boolean' ? 'checked' : 'value'}
                        label={
                          <Space size={8} wrap>
                            <span>
                              {item.displayName ? `${item.displayName} (${item.key})` : item.key}
                            </span>
                            <Tag
                              color={item.source === 'Saved' ? 'blue' : 'default'}
                              data-testid={`setting-source-${item.key}`}
                            >
                              {item.source === 'Saved'
                                ? t('system.settingsSourceSaved')
                                : t('system.settingsSourceDefault')}
                            </Tag>
                            {canSave && item.key !== 'SiteLogoFileId' && (
                              <Button
                                type="link"
                                size="small"
                                icon={<UndoOutlined />}
                                style={{ padding: 0, height: 'auto' }}
                                onClick={() => {
                                  form.setFieldValue(
                                    item.key,
                                    toFormValue({ ...item, value: item.defaultValue }),
                                  );
                                  setIsDirty(true);
                                }}
                              >
                                {t('system.settingsResetField')}
                              </Button>
                            )}
                          </Space>
                        }
                        extra={extraMeta}
                        rules={
                          isOptional
                            ? undefined
                            : [
                                {
                                  required: true,
                                  message: t(
                                    hasSelect
                                      ? 'system.settingsRequiredSelect'
                                      : 'system.settingsRequiredInput',
                                    { key: item.key },
                                  ),
                                },
                              ]
                        }
                      >
                        {renderSettingControl(item)}
                      </Form.Item>
                    );
                  })}

                  {canSave && (
                    <Form.Item>
                      <Space wrap>
                        <Button
                          type="primary"
                          htmlType="submit"
                          icon={<SaveOutlined />}
                          loading={saveGroupMutation.isPending}
                          data-testid="settings-save-btn"
                        >
                          {t('system.settingsSave')}
                        </Button>
                        {activeGroup.group === 'retention' && (
                          <>
                            <Button
                              icon={<ExperimentOutlined />}
                              loading={retentionPreviewMutation.isPending}
                              onClick={() => retentionPreviewMutation.mutate()}
                            >
                              {t('system.retentionPreviewBtn')}
                            </Button>
                            <Button
                              icon={<ScheduleOutlined />}
                              onClick={() => navigate('/jobs/recurring')}
                            >
                              {t('system.retentionGoRecurringBtn')}
                            </Button>
                          </>
                        )}
                      </Space>
                    </Form.Item>
                  )}
                </Form>
              )}
            </>
          )}
        </Card>

        {/* Pre-save ChangeDiff preview & audit reason modal */}
        {pendingSave && (
          <SettingSaveConfirmModal
            pendingSave={pendingSave}
            confirmLoading={saveGroupMutation.isPending}
            getGroupLabel={getGroupLabel}
            labelDiffItem={labelDiffItem}
            onCancel={() => setPendingSave(null)}
            onConfirm={(reason) =>
              saveGroupMutation.mutate({
                group: pendingSave.group,
                values: pendingSave.values,
                reason,
              })
            }
          />
        )}

        {/* Revision history drawer */}
        <Drawer
          open={historyOpen}
          title={t('system.settingsHistoryTitle')}
          size={860}
          destroyOnHidden
          onClose={() => setHistoryOpen(false)}
          extra={
            <Space>
              <Select
                allowClear
                placeholder={t('system.settingsHistoryFilterGroup')}
                style={{ width: 170 }}
                value={historyGroupFilter}
                onChange={(val) => {
                  setHistoryGroupFilter(val);
                  setHistoryPage(1);
                }}
                options={groups.map((grp) => ({
                  value: grp.group,
                  label: getGroupLabel(grp.group, grp.displayName),
                }))}
              />
              <Button
                size="small"
                icon={<ReloadOutlined />}
                loading={historyQuery.isFetching}
                onClick={() => void historyQuery.refetch()}
              >
                {t('common.refresh')}
              </Button>
            </Space>
          }
        >
          <div data-testid="settings-history-drawer">
            <Table<SettingRevisionDto>
              rowKey="id"
              size="small"
              columns={historyColumns}
              dataSource={historyQuery.data?.items ?? []}
              loading={historyQuery.isLoading || historyQuery.isFetching}
              scroll={{ x: 'max-content' }}
              locale={{ emptyText: <Empty description={t('system.settingsHistoryEmpty')} /> }}
              pagination={{
                current: historyPage,
                pageSize: historyPageSize,
                total: historyQuery.data?.total ?? 0,
                showSizeChanger: true,
                showTotal: (total) => t('system.settingsHistoryTotal', { total }),
                onChange: (p, ps) => {
                  setHistoryPage(p);
                  setHistoryPageSize(ps);
                },
              }}
            />
          </div>
        </Drawer>

        {/* View single revision diff modal */}
        {viewingRevision && (
          <SettingRevisionDiffModal
            revision={viewingRevision}
            labelByKey={labelByKey}
            getGroupLabel={getGroupLabel}
            onCancel={() => setViewingRevision(null)}
          />
        )}

        {/* Audited restore preview modal */}
        {restoreTarget && (
          <SettingRestoreModal
            restoreTarget={restoreTarget}
            confirmLoading={restoreMutation.isPending}
            getGroupLabel={getGroupLabel}
            labelDiffItem={labelDiffItem}
            onCancel={() => setRestoreTarget(null)}
            onConfirm={(reason) =>
              restoreMutation.mutate({
                revision: restoreTarget.revision,
                expectedVersion: restoreTarget.currentGroup.versionNumber,
                reason,
              })
            }
          />
        )}

        {/* Retention Dry-Run preview modal */}
        <Modal
          open={Boolean(retentionPreview)}
          title={t('system.retentionPreviewTitle')}
          width={760}
          footer={
            <Button type="primary" onClick={() => setRetentionPreview(null)}>
              {t('common.close')}
            </Button>
          }
          onCancel={() => setRetentionPreview(null)}
        >
          {retentionPreview && (
            <Space orientation="vertical" size="middle" style={{ width: '100%' }}>
              <Alert
                type={retentionPreview.cleanupEnabled ? 'info' : 'warning'}
                showIcon
                title={t('system.retentionPreviewSummary', {
                  time: formatDateTime(retentionPreview.evaluatedAtUtc),
                  status: retentionPreview.cleanupEnabled
                    ? t('system.retentionPreviewEnabled')
                    : t('system.retentionPreviewDisabled'),
                })}
              />
              <Table<RetentionTablePreviewDto>
                rowKey="tableKey"
                size="small"
                pagination={false}
                dataSource={retentionPreview.tables}
                columns={[
                  {
                    title: t('system.retentionColTable'),
                    dataIndex: 'displayName',
                    key: 'displayName',
                  },
                  {
                    title: t('system.retentionColDays'),
                    dataIndex: 'retentionDays',
                    key: 'retentionDays',
                    width: 100,
                    render: (days: number) => t('system.retentionDaysValue', { days }),
                  },
                  {
                    title: t('system.retentionColCutoff'),
                    dataIndex: 'cutoffUtc',
                    key: 'cutoffUtc',
                    width: 170,
                    render: (utc: string) => formatDateTime(utc),
                  },
                  {
                    title: t('system.retentionColCount'),
                    dataIndex: 'eligibleCount',
                    key: 'eligibleCount',
                    width: 120,
                    render: (count: number) => (
                      <Tag color={count > 0 ? 'orange' : 'default'}>{count}</Tag>
                    ),
                  },
                  {
                    title: t('system.retentionColOldest'),
                    dataIndex: 'oldestRecordUtc',
                    key: 'oldestRecordUtc',
                    width: 170,
                    render: (utc?: string | null) => (utc ? formatDateTime(utc) : t('common.none')),
                  },
                ]}
              />
            </Space>
          )}
        </Modal>
      </div>
    </PageContainer>
  );
};
