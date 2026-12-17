import React, { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { PageContainer } from '@ant-design/pro-components/layout';
import {
  Alert,
  App as AntdApp,
  Button,
  Card,
  Descriptions,
  Empty,
  Form,
  Input,
  Modal,
  Skeleton,
  Space,
  Table,
  Tag,
  Tooltip,
  Typography,
  type TableColumnsType,
} from 'antd';
import {
  CheckCircleOutlined,
  ExclamationCircleOutlined,
  LockOutlined,
  PoweroffOutlined,
  ReloadOutlined,
  StopOutlined,
  SyncOutlined,
  WarningOutlined,
} from '@ant-design/icons';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { ApiError } from '@/api/client';
import { useAuth } from '@/app/AuthContext';
import { brandKeys } from '@/app/BrandContext';
import { useDisplayFormat } from '@/app/UserPreferencesContext';
import { filesKeys } from '@/features/files/queryKeys';
import { jobsKeys } from '@/features/jobs/queryKeys';
import { announcementsKeys, notificationsKeys } from '@/features/notifications/queryKeys';
import { schedulesKeys } from '@/features/schedules/queryKeys';
import { settingsKeys } from '@/features/system/queryKeys';
import { formatApiErrorDescription } from '@/shared/formErrors';
import { hasTranslation, useI18n } from '@/shared/i18n';
import { modulesApi } from './api';
import { MODULE_BUTTON_CODES } from './buttonCodes';
import { modulesKeys } from './queryKeys';
import type {
  ModuleDesiredStatus,
  ModuleRuntimeStatus,
  ModuleStateChangePreviewDto,
  ModuleStatusDto,
} from './types';

const STATUS_META: Record<ModuleRuntimeStatus, { color: string; icon: React.ReactNode }> = {
  Enabled: { color: 'success', icon: <CheckCircleOutlined /> },
  Draining: { color: 'processing', icon: <SyncOutlined spin /> },
  Disabled: { color: 'default', icon: <StopOutlined /> },
  PendingRestart: { color: 'warning', icon: <WarningOutlined /> },
  ConfigError: { color: 'error', icon: <ExclamationCircleOutlined /> },
};

interface PendingToggleTarget {
  module: ModuleStatusDto;
  targetState: ModuleDesiredStatus;
}

export const ModulesPage: React.FC = () => {
  const { message } = AntdApp.useApp();
  const { t } = useI18n();
  const diagnostic = useCallback((text: string) => {
    const code = /^\[([A-Z_]+)\]/.exec(text)?.[1];
    const key = `modules.check.${code}`;
    return code && hasTranslation(key) ? `[${code}] ${t(key)}` : text;
  }, [t]);
  const moduleName = useCallback((key: string, name: string) => {
    const label = `modules.name.${key}`;
    return hasTranslation(label) ? t(label) : name;
  }, [t]);
  const { hasPermission, hasButton, refreshUser } = useAuth();
  const { formatDateTime } = useDisplayFormat();
  const qc = useQueryClient();

  const canManage =
    hasPermission('modules.manage') && hasButton(MODULE_BUTTON_CODES.MANAGE);

  const [target, setTarget] = useState<PendingToggleTarget | null>(null);
  const [preview, setPreview] = useState<ModuleStateChangePreviewDto | null>(null);
  const [previewError, setPreviewError] = useState<string | null>(null);
  const [executeError, setExecuteError] = useState<string | null>(null);
  const [conflictDetected, setConflictDetected] = useState(false);
  const [reasonForm] = Form.useForm<{ reason: string }>();
  const prevDrainingRef = useRef<Set<string>>(new Set());

  const syncAfterModuleChange = useCallback(async () => {
    await refreshUser();
    await Promise.all([
      qc.invalidateQueries({ queryKey: modulesKeys.all }),
      qc.invalidateQueries({ queryKey: schedulesKeys.all }),
      qc.invalidateQueries({ queryKey: announcementsKeys.all }),
      qc.invalidateQueries({ queryKey: notificationsKeys.all }),
      qc.invalidateQueries({ queryKey: jobsKeys.all }),
      qc.invalidateQueries({ queryKey: filesKeys.all }),
      qc.invalidateQueries({ queryKey: settingsKeys.all }),
      qc.invalidateQueries({ queryKey: brandKeys.public }),
    ]);
  }, [qc, refreshUser]);

  const query = useQuery({
    queryKey: modulesKeys.all,
    queryFn: ({ signal }) => modulesApi.list(signal),
    refetchInterval: (q) => {
      const hasDraining = q.state.data?.some((m) => m.status === 'Draining');
      return hasDraining ? 3_000 : false;
    },
  });

  // Detect Draining -> Disabled transition automatically and refresh navigation/user state
  useEffect(() => {
    const items = query.data;
    if (!items) return;
    const currentDraining = new Set(
      items.filter((m) => m.status === 'Draining').map((m) => m.key),
    );
    const finished = [...prevDrainingRef.current].filter((key) => {
      const found = items.find((m) => m.key === key);
      return found && found.status === 'Disabled';
    });
    prevDrainingRef.current = currentDraining;
    if (finished.length > 0) {
      for (const key of finished) {
        const mod = items.find((m) => m.key === key);
        message.info(t('modules.msgDrainFinished', { name: moduleName(key, mod?.name ?? key) }));
      }
      void syncAfterModuleChange();
    }
  }, [message, moduleName, query.data, syncAfterModuleChange, t]);

  const previewMutation = useMutation({
    mutationFn: ({ key, targetState }: { key: string; targetState: ModuleDesiredStatus }) =>
      modulesApi.preview(key, { targetState }),
    onSuccess: (data) => {
      setPreview(data);
      setPreviewError(null);
      setConflictDetected(false);
      setExecuteError(null);
    },
    onError: (err) => {
      setPreview(null);
      setPreviewError(formatApiErrorDescription(err, t('modules.previewFailed')));
    },
  });

  const executeMutation = useMutation({
    mutationFn: async (reason: string) => {
      if (!target || !preview) throw new Error('Missing preview');
      return modulesApi.updateState(target.module.key, {
        targetState: target.targetState,
        rowVersion: preview.rowVersion,
        reason: reason.trim(),
      });
    },
    onSuccess: async (updated) => {
      const label = moduleName(updated.key, updated.name || target?.module.name || updated.key);
      if (updated.status === 'Draining') {
        message.info(t('modules.msgDraining', { name: label }));
      } else if (updated.status === 'PendingRestart') {
        message.warning(t('modules.msgPendingRestart', { name: label }));
      } else if (updated.status === 'Disabled') {
        message.success(t('modules.msgDisabled', { name: label }));
      } else {
        message.success(t('modules.msgEnabled', { name: label }));
      }
      setTarget(null);
      setPreview(null);
      setExecuteError(null);
      setConflictDetected(false);
      reasonForm.resetFields();
      await syncAfterModuleChange();
    },
    onError: (err) => {
      if (err instanceof ApiError && err.status === 409) {
        setConflictDetected(true);
        setExecuteError(err.localizedMessage || t('modules.conflictDesc'));
        return;
      }
      setExecuteError(formatApiErrorDescription(err, t('modules.executeFailed')));
    },
  });

  const openTogglePreview = (mod: ModuleStatusDto, targetState: ModuleDesiredStatus) => {
    setTarget({ module: mod, targetState });
    setPreview(null);
    setPreviewError(null);
    setExecuteError(null);
    setConflictDetected(false);
    reasonForm.resetFields();
    previewMutation.mutate({ key: mod.key, targetState });
  };

  const closePreviewModal = () => {
    if (executeMutation.isPending) return;
    setTarget(null);
    setPreview(null);
    setPreviewError(null);
    setExecuteError(null);
    setConflictDetected(false);
    reasonForm.resetFields();
  };

  const columns = useMemo<TableColumnsType<ModuleStatusDto>>(
    () => [
      {
        title: t('modules.colModule'),
        key: 'module',
        width: 250,
        render: (_, record) => (
          <Space orientation="vertical" size={2}>
            <Space size={6} wrap>
              <Typography.Text strong>{moduleName(record.key, record.name)}</Typography.Text>
              <Tag color={record.isRequired ? 'gold' : 'blue'}>
                {record.isRequired ? t('modules.badgeCore') : t('modules.badgeOptional')}
              </Tag>
              {record.requiresRestart && (
                <Tag color="purple">{t('modules.badgeRestart')}</Tag>
              )}
            </Space>
            <Typography.Text type="secondary" style={{ fontSize: 12 }}>
              {record.key} · v{record.version}
            </Typography.Text>
            {record.description && (
              <Typography.Text type="secondary" style={{ fontSize: 12 }}>
                {record.description}
              </Typography.Text>
            )}
          </Space>
        ),
      },
      {
        title: t('modules.colStatus'),
        dataIndex: 'status',
        key: 'status',
        width: 140,
        render: (status: ModuleRuntimeStatus, record) => {
          const meta = STATUS_META[status] ?? { color: 'default', icon: null };
          return (
            <Tag
              color={meta.color}
              icon={meta.icon}
              data-testid={`module-status-${record.key}`}
            >
              {t(`modules.status.${status}`)}
            </Tag>
          );
        },
      },
      {
        title: t('modules.colDependencies'),
        key: 'dependencies',
        width: 240,
        render: (_, record) => (
          <Space orientation="vertical" size={4}>
            <div>
              <Typography.Text type="secondary" style={{ fontSize: 12, marginRight: 4 }}>
                {t('modules.dependsOn')}:
              </Typography.Text>
              {record.dependencies.length > 0 ? (
                record.dependencies.map((dep) => <Tag key={dep}>{dep}</Tag>)
              ) : (
                <Typography.Text type="secondary">{t('common.none')}</Typography.Text>
              )}
            </div>
            <div>
              <Typography.Text type="secondary" style={{ fontSize: 12, marginRight: 4 }}>
                {t('modules.dependedBy')}:
              </Typography.Text>
              {record.dependents.length > 0 ? (
                record.dependents.map((dep) => (
                  <Tag key={dep} color="geekblue">
                    {dep}
                  </Tag>
                ))
              ) : (
                <Typography.Text type="secondary">{t('common.none')}</Typography.Text>
              )}
            </div>
          </Space>
        ),
      },
      {
        title: t('modules.colRuntime'),
        key: 'runtime',
        width: 170,
        render: (_, record) => (
          <Space orientation="vertical" size={2}>
            <Typography.Text style={{ fontSize: 12 }}>
              {t('modules.inFlightJobs', { count: record.inFlightJobCount })}
            </Typography.Text>
            <Typography.Text style={{ fontSize: 12 }}>
              {t('modules.activeSchedules', { count: record.activeScheduleCount })}
            </Typography.Text>
          </Space>
        ),
      },
      {
        title: t('modules.colHealth'),
        key: 'health',
        width: 170,
        render: (_, record) =>
          record.configHealthy ? (
            <Tag color="success">{t('modules.healthOk')}</Tag>
          ) : (
            <Tooltip title={record.diagnostics.map(diagnostic).join('; ')}>
              <Tag color="error" icon={<ExclamationCircleOutlined />}>
                {t('modules.healthError')}
              </Tag>
            </Tooltip>
          ),
      },
      {
        title: t('modules.colLastChange'),
        key: 'lastChange',
        width: 210,
        render: (_, record) =>
          record.updatedAtUtc ? (
            <Space orientation="vertical" size={0}>
              <Typography.Text style={{ fontSize: 12 }}>
                {record.updatedByName || '-'} · {formatDateTime(record.updatedAtUtc)}
              </Typography.Text>
              {record.reason && (
                <Typography.Text type="secondary" style={{ fontSize: 12 }} ellipsis={{ tooltip: record.reason }}>
                  {record.reason}
                </Typography.Text>
              )}
            </Space>
          ) : (
            '-'
          ),
      },
      {
        title: t('common.actions'),
        key: 'actions',
        width: 140,
        fixed: 'right',
        render: (_, record) => {
          if (record.isRequired) {
            return (
              <Tag icon={<LockOutlined />} data-testid={`module-readonly-${record.key}`}>
                {t('modules.coreReadonly')}
              </Tag>
            );
          }
          if (!canManage) return null;

          const canDisable = record.status === 'Enabled' || record.status === 'PendingRestart';
          const canEnable =
            record.status === 'Disabled' ||
            record.status === 'ConfigError' ||
            record.status === 'Draining';

          return (
            <Space size={4}>
              {canDisable && (
                <Button
                  type="link"
                  danger
                  size="small"
                  icon={<StopOutlined />}
                  data-testid={`module-disable-${record.key}`}
                  onClick={() => openTogglePreview(record, 'Disabled')}
                >
                  {t('modules.actionDisable')}
                </Button>
              )}
              {canEnable && (
                <Button
                  type="link"
                  size="small"
                  icon={<PoweroffOutlined />}
                  data-testid={`module-enable-${record.key}`}
                  onClick={() => openTogglePreview(record, 'Enabled')}
                >
                  {t('modules.actionEnable')}
                </Button>
              )}
            </Space>
          );
        },
      },
    ],
    // eslint-disable-next-line react-hooks/exhaustive-deps
    [canManage, diagnostic, formatDateTime, moduleName, t],
  );

  const renderSurfaceTags = (items: readonly string[]) =>
    items.length > 0 ? (
      <Space size={[4, 4]} wrap>
        {items.map((item) => (
          <Tag key={item}>{item}</Tag>
        ))}
      </Space>
    ) : (
      <Typography.Text type="secondary">{t('common.none')}</Typography.Text>
    );

  return (
    <PageContainer
      title={<h1>{t('modules.title')}</h1>}
      content={t('modules.subtitle')}
      extra={
        <Button
          icon={<ReloadOutlined />}
          loading={query.isFetching}
          onClick={() => void query.refetch()}
        >
          {t('common.refresh')}
        </Button>
      }
    >
      <div className="page-stack" data-testid="modules-page">
        {query.isError && (
          <Alert
            type="error"
            showIcon
            title={t('modules.loadError')}
            description={formatApiErrorDescription(query.error)}
            action={
              <Button size="small" onClick={() => void query.refetch()}>
                {t('common.retry')}
              </Button>
            }
          />
        )}

        <Card title={t('modules.tableTitle')}>
          <Table<ModuleStatusDto>
            rowKey="key"
            columns={columns}
            dataSource={query.data ?? []}
            loading={query.isLoading || query.isFetching}
            pagination={false}
            scroll={{ x: 1280 }}
            locale={{ emptyText: <Empty description={t('modules.empty')} /> }}
          />
        </Card>

        <Modal
          open={Boolean(target)}
          width={680}
          destroyOnHidden
          title={
            target
              ? t(
                  target.targetState === 'Enabled'
                    ? 'modules.previewTitleEnable'
                    : 'modules.previewTitleDisable',
                  { name: moduleName(target.module.key, target.module.name) },
                )
              : ''
          }
          onCancel={closePreviewModal}
          okText={
            target?.targetState === 'Enabled'
              ? t('modules.confirmEnable')
              : t('modules.confirmDisable')
          }
          cancelText={t('common.cancel')}
          okButtonProps={{
            danger: target?.targetState === 'Disabled',
            disabled:
              previewMutation.isPending ||
              !preview ||
              !preview.canExecute ||
              conflictDetected,
            loading: executeMutation.isPending,
            'data-testid': 'module-preview-confirm-btn',
          } as React.ComponentProps<typeof Button>}
          onOk={() => reasonForm.submit()}
        >
          <div data-testid="module-preview-modal">
            {previewMutation.isPending ? (
              <Skeleton active paragraph={{ rows: 5 }} />
            ) : previewError ? (
              <Alert
                type="error"
                showIcon
                title={t('modules.previewFailed')}
                description={previewError}
                action={
                  target && (
                    <Button
                      size="small"
                      onClick={() =>
                        previewMutation.mutate({
                          key: target.module.key,
                          targetState: target.targetState,
                        })
                      }
                    >
                      {t('common.retry')}
                    </Button>
                  )
                }
              />
            ) : preview ? (
              <Space orientation="vertical" size={14} style={{ width: '100%' }}>
                {conflictDetected && (
                  <Alert
                    type="warning"
                    showIcon
                    title={t('modules.conflictTitle')}
                    description={executeError || t('modules.conflictDesc')}
                    action={
                      target && (
                        <Button
                          size="small"
                          data-testid="module-repreview-btn"
                          onClick={() =>
                            previewMutation.mutate({
                              key: target.module.key,
                              targetState: target.targetState,
                            })
                          }
                        >
                          {t('modules.repreview')}
                        </Button>
                      )
                    }
                  />
                )}

                {executeError && !conflictDetected && (
                  <Alert type="error" showIcon title={executeError} />
                )}

                {preview.blockers.length > 0 && (
                  <Alert
                    type="error"
                    showIcon
                    data-testid="module-preview-blockers"
                    title={t('modules.previewBlockersTitle')}
                    description={
                      <ul style={{ margin: 0, paddingLeft: 18 }}>
                        {preview.blockers.map((blocker, idx) => {
                          const [code, dependency] = blocker.split(':');
                          const key = `modules.blocker.${code}`;
                          if (dependency && hasTranslation(key)) {
                            const name = moduleName(dependency, dependency);
                            return <li key={idx}>{t(key, { module: name === dependency ? name : `${name} (${dependency})` })}</li>;
                          }
                          return <li key={idx}>{hasTranslation(`errors.${blocker}`) ? t(`errors.${blocker}`) : diagnostic(blocker)}</li>;
                        })}
                      </ul>
                    }
                  />
                )}

                {(preview.warnings.length > 0 ||
                  preview.willDrain ||
                  preview.willRequireRestart ||
                  (target?.targetState === 'Disabled' && preview.activeScheduleCount > 0) ||
                  target?.targetState === 'Enabled') && (
                  <Alert
                    type="warning"
                    showIcon
                    data-testid="module-preview-warnings"
                    title={t('modules.previewWarningsTitle')}
                    description={
                      <ul style={{ margin: 0, paddingLeft: 18 }}>
                        {preview.willDrain && (
                          <li>
                            {t('modules.previewWillDrain', { count: preview.inFlightJobCount })}
                          </li>
                        )}
                        {target?.targetState === 'Disabled' && preview.activeScheduleCount > 0 && (
                          <li>
                            {t('modules.previewActiveSchedules', {
                              count: preview.activeScheduleCount,
                            })}
                          </li>
                        )}
                        {preview.willRequireRestart && (
                          <li>{t('modules.previewWillRequireRestart')}</li>
                        )}
                        {target?.targetState === 'Enabled' && (
                          <li>{t('modules.previewReenableNote')}</li>
                        )}
                        {preview.warnings.map((w, idx) => (
                          <li key={`warn-${idx}`}>{w}</li>
                        ))}
                      </ul>
                    }
                  />
                )}

                <Descriptions size="small" bordered column={1}>
                  <Descriptions.Item label={t('modules.surfaceMenus')}>
                    {renderSurfaceTags(preview.affectedMenus)}
                  </Descriptions.Item>
                  <Descriptions.Item label={t('modules.surfacePermissions')}>
                    {renderSurfaceTags(preview.affectedPermissions)}
                  </Descriptions.Item>
                  <Descriptions.Item label={t('modules.surfaceJobTypes')}>
                    {renderSurfaceTags(preview.affectedJobTypes)}
                  </Descriptions.Item>
                  <Descriptions.Item label={t('modules.surfaceCards')}>
                    {renderSurfaceTags(preview.affectedCards)}
                  </Descriptions.Item>
                </Descriptions>

                {preview.canExecute && (
                  <Form<{ reason: string }>
                    form={reasonForm}
                    layout="vertical"
                    onFinish={({ reason }) => {
                      setExecuteError(null);
                      setConflictDetected(false);
                      executeMutation.mutate(reason);
                    }}
                  >
                    <Form.Item
                      name="reason"
                      label={t('common.reason')}
                      rules={[
                        { required: true, whitespace: true, message: t('common.reasonRequired') },
                      ]}
                    >
                      <Input.TextArea
                        rows={3}
                        maxLength={500}
                        placeholder={t('common.reasonPlaceholder')}
                        data-testid="module-reason-input"
                      />
                    </Form.Item>
                  </Form>
                )}
              </Space>
            ) : null}
          </div>
        </Modal>
      </div>
    </PageContainer>
  );
};
