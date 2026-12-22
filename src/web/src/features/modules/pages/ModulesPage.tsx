import React, { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { PageContainer } from '@ant-design/pro-components/layout';
import {
  App as AntdApp,
  Button,
  Card,
  Empty,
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
  RobotOutlined,
  StopOutlined,
  SyncOutlined,
  WarningOutlined,
} from '@ant-design/icons';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { useAuth } from '@/app/providers/AuthContext';
import { brandKeys } from '@/app/providers/BrandContext';
import { useDisplayFormat } from '@/app/providers/UserPreferencesContext';
import { filesKeys } from '@/features/files/api/queryKeys';
import { jobsKeys } from '@/features/jobs/api/queryKeys';
import { announcementsKeys, notificationsKeys } from '@/features/notifications/api/queryKeys';
import { settingsKeys } from '@/features/system/api/queryKeys';
import { useResizableColumns } from '@/shared/hooks/useResizableColumns';
import { hasTranslation, useI18n } from '@/shared/i18n';
import { modulesApi } from '../api';
import {
  ModuleTogglePreviewModal,
  type PendingModuleToggleTarget,
} from '../components/ModuleTogglePreviewModal';
import { ModuleAgentPolicyDrawer } from '../components/ModuleAgentPolicyDrawer';
import { agentsKeys } from '@/features/agents/api/queryKeys';
import { MODULE_BUTTON_CODES } from '../constants/buttonCodes';
import { modulesKeys } from '../api/queryKeys';
import type {
  ModuleDesiredStatus,
  ModuleRuntimeStatus,
  ModuleStatusDto,
} from '../types';

const STATUS_META: Record<ModuleRuntimeStatus, { color: string; icon: React.ReactNode }> = {
  Enabled: { color: 'success', icon: <CheckCircleOutlined /> },
  Draining: { color: 'processing', icon: <SyncOutlined spin /> },
  Disabled: { color: 'default', icon: <StopOutlined /> },
  PendingRestart: { color: 'warning', icon: <WarningOutlined /> },
  ConfigError: { color: 'error', icon: <ExclamationCircleOutlined /> },
};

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

  const [target, setTarget] = useState<PendingModuleToggleTarget | null>(null);
  const [aiPolicyTarget, setAiPolicyTarget] = useState<ModuleStatusDto | null>(null);
  const prevDrainingRef = useRef<Set<string>>(new Set());

  const syncAfterModuleChange = useCallback(async () => {
    await refreshUser();
    await Promise.all([
      qc.invalidateQueries({ queryKey: modulesKeys.all }),
      qc.invalidateQueries({ queryKey: announcementsKeys.all }),
      qc.invalidateQueries({ queryKey: notificationsKeys.all }),
      qc.invalidateQueries({ queryKey: jobsKeys.all }),
      qc.invalidateQueries({ queryKey: filesKeys.all }),
      qc.invalidateQueries({ queryKey: settingsKeys.all }),
      qc.invalidateQueries({ queryKey: brandKeys.public }),
      qc.invalidateQueries({ queryKey: agentsKeys.catalog }),
      qc.invalidateQueries({ queryKey: agentsKeys.toolingCatalog }),
    ]);
  }, [qc, refreshUser]);

  const query = useQuery({
    queryKey: modulesKeys.all,
    queryFn: ({ signal }) => modulesApi.list(signal),
    refetchInterval: (q) => {
      if (typeof document !== 'undefined' && document.visibilityState === 'hidden') return false;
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

  const openTogglePreview = (mod: ModuleStatusDto, targetState: ModuleDesiredStatus) => {
    setTarget({ module: mod, targetState });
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
        title: t('modules.colAiCapability'),
        key: 'aiCapability',
        width: 210,
        render: (_, record) => {
          const cap = record.agentCapability;
          if (!cap) return '-';
          const totalTools = cap.readToolCount + cap.writeToolCount;
          return (
            <Space orientation="vertical" size={2}>
              <Space size={4} wrap>
                <Tag
                  color={cap.isAiEnabled ? 'geekblue' : 'default'}
                  icon={<RobotOutlined />}
                  data-testid={`module-ai-status-${record.key}`}
                >
                  {cap.isAiEnabled ? t('modules.aiStatusEnabled') : t('modules.aiStatusDisabled')}
                </Tag>
                {cap.disabledToolCount > 0 && (
                  <Tag color="warning">
                    {t('modules.aiKilledToolsBadge', { count: cap.disabledToolCount })}
                  </Tag>
                )}
                {cap.promptInjectionMode === 'Disabled' ? (
                  <Tag color="default">{t('modules.aiPromptDisabledTag')}</Tag>
                ) : cap.hasCustomPrompt ? (
                  <Tag color="purple" data-testid={`module-ai-prompt-${record.key}`}>
                    {t('modules.aiPromptCustomTag')}
                  </Tag>
                ) : cap.hasPromptGuidance ? (
                  <Tag color="cyan" data-testid={`module-ai-prompt-${record.key}`}>
                    {t('modules.aiPromptDefaultTag')}
                  </Tag>
                ) : null}
              </Space>
              {totalTools > 0 ? (
                <Typography.Text type="secondary" style={{ fontSize: 12 }}>
                  {t('modules.aiToolSummary', {
                    active: cap.activeToolCount,
                    total: totalTools,
                    write: cap.writeToolCount,
                  })}
                </Typography.Text>
              ) : (
                <Typography.Text type="secondary" style={{ fontSize: 12 }}>
                  {t('modules.aiCopilotOnly')}
                </Typography.Text>
              )}
            </Space>
          );
        },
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
        width: 190,
        fixed: 'right',
        render: (_, record) => {
          const aiConfigButton = canManage ? (
            <Button
              type="link"
              size="small"
              icon={<RobotOutlined />}
              data-testid={`module-ai-config-${record.key}`}
              onClick={() => setAiPolicyTarget(record)}
            >
              {t('modules.actionConfigureAi')}
            </Button>
          ) : null;

          if (record.isRequired) {
            return (
              <Space size={4}>
                {aiConfigButton}
                <Tag icon={<LockOutlined />} data-testid={`module-readonly-${record.key}`}>
                  {t('modules.coreReadonly')}
                </Tag>
              </Space>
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
              {aiConfigButton}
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
    [canManage, diagnostic, formatDateTime, moduleName, t],
  );

  const { columns: resizableColumns, components: tableComponents } = useResizableColumns(columns, {
    tableKey: 'modules.list',
  });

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
        <Card title={t('modules.tableTitle')}>
          <Table<ModuleStatusDto>
            rowKey="key"
            columns={resizableColumns}
            components={tableComponents}
            dataSource={query.data ?? []}
            loading={query.isLoading || query.isFetching}
            pagination={false}
            scroll={{ x: 1280 }}
            locale={{ emptyText: <Empty description={t('modules.empty')} /> }}
          />
        </Card>

        {target && (
          <ModuleTogglePreviewModal
            key={`${target.module.key}:${target.targetState}`}
            target={target}
            moduleName={moduleName}
            diagnostic={diagnostic}
            onClose={() => setTarget(null)}
            onChanged={syncAfterModuleChange}
          />
        )}

        <ModuleAgentPolicyDrawer
          module={aiPolicyTarget}
          moduleName={moduleName}
          canManage={canManage}
          onClose={() => setAiPolicyTarget(null)}
        />
      </div>
    </PageContainer>
  );
};
