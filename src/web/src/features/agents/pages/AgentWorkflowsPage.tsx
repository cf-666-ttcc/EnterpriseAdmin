import React, { useMemo, useState } from 'react';
import { PageContainer } from '@ant-design/pro-components/layout';
import {
  App as AntdApp,
  Button,
  Card,
  Popconfirm,
  Select,
  Space,
  Table,
  Tabs,
  Tag,
  Typography,
} from 'antd';
import type { ColumnsType } from 'antd/es/table';
import {
  ApartmentOutlined,
  CopyOutlined,
  DeleteOutlined,
  EditOutlined,
  EyeOutlined,
  PlayCircleOutlined,
  PlusOutlined,
  ReloadOutlined,
  SafetyCertificateOutlined,
} from '@ant-design/icons';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useSearchParams } from 'react-router-dom';
import { ApiError } from '@/api/client';
import { useAuth } from '@/app/providers/AuthContext';
import { useDisplayFormat } from '@/app/providers/UserPreferencesContext';
import { useI18n } from '@/shared/i18n';
import { agentsApi } from '../api';
import { agentsKeys } from '../api/queryKeys';
import { AgentWorkflowFormDrawer } from '../components/AgentWorkflowFormDrawer';
import { AgentWorkflowRunDrawer } from '../components/AgentWorkflowRunDrawer';
import type {
  AgentWorkflowDetailDto,
  AgentWorkflowRunSummaryDto,
  AgentWorkflowSummaryDto,
} from '../types';

function patternTagColor(pattern: string): string {
  switch (pattern) {
    case 'Sequential':
      return 'blue';
    case 'Concurrent':
      return 'cyan';
    case 'Handoff':
      return 'purple';
    case 'GroupChat':
      return 'geekblue';
    case 'Magentic':
      return 'magenta';
    case 'WriterCritic':
      return 'gold';
    default:
      return 'default';
  }
}

function runStatusColor(status: string): string {
  switch (status) {
    case 'Completed':
      return 'success';
    case 'Running':
    case 'Queued':
      return 'processing';
    case 'WaitingApproval':
      return 'warning';
    case 'Failed':
      return 'error';
    default:
      return 'default';
  }
}

export const AgentWorkflowsPage: React.FC = () => {
  const { t } = useI18n();
  const { message } = AntdApp.useApp();
  const { hasPermission } = useAuth();
  const { formatDateTime } = useDisplayFormat();
  const qc = useQueryClient();
  const [searchParams, setSearchParams] = useSearchParams();

  const canManage = hasPermission('agents.manage');
  const deepLinkedRunId = searchParams.get('runId')?.trim() || null;

  const [activeTab, setActiveTab] = useState<string>(() => (deepLinkedRunId ? 'runs' : 'templates'));
  const [formOpen, setFormOpen] = useState(false);
  const [editingWorkflow, setEditingWorkflow] = useState<AgentWorkflowDetailDto | null>(null);
  const [runDrawerWorkflow, setRunDrawerWorkflow] = useState<AgentWorkflowDetailDto | null>(null);
  const [selectedRunId, setSelectedRunId] = useState<string | null>(deepLinkedRunId);
  const [runDrawerOpen, setRunDrawerOpen] = useState<boolean>(() => Boolean(deepLinkedRunId));
  const [runWorkflowFilter, setRunWorkflowFilter] = useState<string | undefined>(undefined);
  const [runStatusFilter, setRunStatusFilter] = useState<string | undefined>(undefined);

  const catalogQuery = useQuery({
    queryKey: agentsKeys.catalog,
    queryFn: ({ signal }) => agentsApi.getCatalog(signal),
  });

  const workflowsQuery = useQuery({
    queryKey: agentsKeys.workflows,
    queryFn: ({ signal }) => agentsApi.listWorkflows(canManage, signal),
  });

  const runsQuery = useQuery({
    queryKey: agentsKeys.workflowRuns(),
    queryFn: ({ signal }) => agentsApi.listWorkflowRuns(null, 50, signal),
    refetchInterval: (query) => {
      const hasActive = (query.state.data ?? []).some(
        (r) => r.status === 'Queued' || r.status === 'Running',
      );
      return hasActive ? 3000 : false;
    },
  });

  const filteredRuns = useMemo(
    () =>
      (runsQuery.data ?? []).filter((run) => {
        if (runWorkflowFilter && run.workflowId !== runWorkflowFilter) return false;
        if (runStatusFilter && run.status !== runStatusFilter) return false;
        return true;
      }),
    [runStatusFilter, runWorkflowFilter, runsQuery.data],
  );

  const cloneMutation = useMutation({
    mutationFn: (id: string) => agentsApi.cloneWorkflow(id),
    onSuccess: async (cloned) => {
      message.success(t('agents.workflowsCloneSuccess', { name: cloned.displayName }));
      await qc.invalidateQueries({ queryKey: agentsKeys.workflows });
    },
    onError: (err) => {
      message.error(err instanceof ApiError ? err.localizedMessage : t('agents.loadError'));
    },
  });

  const deleteMutation = useMutation({
    mutationFn: (id: string) => agentsApi.deleteWorkflow(id),
    onSuccess: async () => {
      message.success(t('agents.workflowsDeleteSuccess'));
      await qc.invalidateQueries({ queryKey: agentsKeys.workflows });
    },
    onError: (err) => {
      message.error(err instanceof ApiError ? err.localizedMessage : t('agents.loadError'));
    },
  });

  const handleOpenCreate = () => {
    setEditingWorkflow(null);
    setFormOpen(true);
  };

  const handleOpenEdit = async (id: string) => {
    try {
      const detail = await agentsApi.getWorkflow(id);
      setEditingWorkflow(detail);
      setFormOpen(true);
    } catch (err) {
      message.error(err instanceof ApiError ? err.localizedMessage : t('agents.loadError'));
    }
  };

  const handleOpenStartRun = async (id: string) => {
    try {
      const detail = await agentsApi.getWorkflow(id);
      setSelectedRunId(null);
      setRunDrawerWorkflow(detail);
      setRunDrawerOpen(true);
    } catch (err) {
      message.error(err instanceof ApiError ? err.localizedMessage : t('agents.loadError'));
    }
  };

  const handleInspectRun = (runId: string) => {
    setRunDrawerWorkflow(null);
    setSelectedRunId(runId);
    setRunDrawerOpen(true);
  };

  const handleCloseRunDrawer = () => {
    setRunDrawerOpen(false);
    setRunDrawerWorkflow(null);
    setSelectedRunId(null);
    if (searchParams.has('runId')) {
      const next = new URLSearchParams(searchParams);
      next.delete('runId');
      setSearchParams(next, { replace: true });
    }
  };

  const handleRefresh = () => {
    void Promise.all([
      qc.invalidateQueries({ queryKey: agentsKeys.workflows }),
      qc.invalidateQueries({ queryKey: agentsKeys.workflowRuns() }),
    ]);
  };

  const patternLabel = (pattern: string): string => {
    switch (pattern) {
      case 'Sequential':
        return t('agents.workflowsPatternSequential');
      case 'Concurrent':
        return t('agents.workflowsPatternConcurrent');
      case 'Handoff':
        return t('agents.workflowsPatternHandoff');
      case 'GroupChat':
        return t('agents.workflowsPatternGroupChat');
      case 'Magentic':
        return t('agents.workflowsPatternMagentic');
      case 'WriterCritic':
        return t('agents.workflowsPatternWriterCritic');
      default:
        return pattern;
    }
  };

  const statusLabel = (status: string): string => {
    switch (status) {
      case 'Queued':
        return t('agents.workflowsStatusQueued');
      case 'Running':
        return t('agents.workflowsStatusRunning');
      case 'WaitingApproval':
        return t('agents.workflowsStatusWaitingApproval');
      case 'Completed':
        return t('agents.workflowsStatusCompleted');
      case 'Failed':
        return t('agents.workflowsStatusFailed');
      case 'Cancelled':
        return t('agents.workflowsStatusCancelled');
      default:
        return status;
    }
  };

  const templateColumns = useMemo<ColumnsType<AgentWorkflowSummaryDto>>(
    () => [
      {
        title: t('agents.workflowsColName'),
        dataIndex: 'displayName',
        key: 'displayName',
        render: (_val, row) => (
          <div>
            <Space size={6} wrap>
              <ApartmentOutlined />
              <Typography.Text strong>{row.displayName}</Typography.Text>
              <Tag color={row.isBuiltIn ? 'default' : 'blue'}>
                {row.isBuiltIn ? t('agents.workflowsBuiltInTag') : t('agents.workflowsCustomTag')}
              </Tag>
              {row.hasApprovalGate ? (
                <Tag icon={<SafetyCertificateOutlined />} color="warning">
                  {t('agents.workflowsHasApprovalTag')}
                </Tag>
              ) : null}
              {row.publishAsAgent ? (
                <Tag color="geekblue">{t('agents.workflowsPublishedAsAgentTag')}</Tag>
              ) : null}
            </Space>
            <div>
              <Typography.Text type="secondary" style={{ fontSize: 12 }}>
                {row.description}
              </Typography.Text>
            </div>
          </div>
        ),
      },
      {
        title: t('agents.workflowsColPattern'),
        dataIndex: 'pattern',
        key: 'pattern',
        width: 175,
        render: (p: string) => <Tag color={patternTagColor(p)}>{patternLabel(p)}</Tag>,
      },
      {
        title: t('agents.workflowsColNodes'),
        dataIndex: 'nodeCount',
        key: 'nodeCount',
        width: 90,
        align: 'center',
      },
      {
        title: t('agents.workflowsColStatus'),
        dataIndex: 'isEnabled',
        key: 'isEnabled',
        width: 95,
        render: (enabled: boolean) => (
          <Tag color={enabled ? 'success' : 'default'}>
            {enabled ? t('common.enabled') : t('common.disabled')}
          </Tag>
        ),
      },
      {
        title: t('agents.workflowsColRuns'),
        dataIndex: 'runCount',
        key: 'runCount',
        width: 90,
        align: 'center',
      },
      {
        title: t('agents.workflowsColUpdated'),
        dataIndex: 'updatedAtUtc',
        key: 'updatedAtUtc',
        width: 170,
        render: (v: string) => formatDateTime(v),
      },
      {
        title: t('agents.workflowsColActions'),
        key: 'actions',
        width: 240,
        render: (_val, row) => (
          <Space size={4} wrap>
            <Button
              size="small"
              type="primary"
              ghost
              icon={<PlayCircleOutlined />}
              disabled={!row.isEnabled}
              data-testid={`workflow-run-btn-${row.slug}`}
              onClick={() => void handleOpenStartRun(row.id)}
            >
              {t('agents.workflowsActionRun')}
            </Button>
            {canManage ? (
              <>
                <Button
                  size="small"
                  icon={<EditOutlined />}
                  onClick={() => void handleOpenEdit(row.id)}
                >
                  {t('agents.workflowsActionEdit')}
                </Button>
                <Button
                  size="small"
                  icon={<CopyOutlined />}
                  loading={cloneMutation.isPending}
                  onClick={() => cloneMutation.mutate(row.id)}
                >
                  {t('agents.workflowsActionClone')}
                </Button>
                {!row.isBuiltIn ? (
                  <Popconfirm
                    title={t('agents.workflowsDeleteConfirm')}
                    onConfirm={() => deleteMutation.mutate(row.id)}
                  >
                    <Button size="small" danger icon={<DeleteOutlined />} />
                  </Popconfirm>
                ) : null}
              </>
            ) : null}
          </Space>
        ),
      },
    ],
    // eslint-disable-next-line react-hooks/exhaustive-deps
    [canManage, cloneMutation.isPending, formatDateTime, t],
  );

  const runColumns = useMemo<ColumnsType<AgentWorkflowRunSummaryDto>>(
    () => [
      {
        title: t('agents.workflowsRunColWorkflow'),
        dataIndex: 'workflowNameSnapshot',
        key: 'workflowNameSnapshot',
        width: 220,
        render: (_val, row) => (
          <Space orientation="vertical" size={2}>
            <Typography.Text strong>{row.workflowNameSnapshot}</Typography.Text>
            <Tag color={patternTagColor(row.patternSnapshot)} style={{ width: 'fit-content' }}>
              {row.patternSnapshot}
            </Tag>
          </Space>
        ),
      },
      {
        title: t('agents.workflowsRunColPrompt'),
        dataIndex: 'prompt',
        key: 'prompt',
        ellipsis: true,
      },
      {
        title: t('agents.workflowsRunColStatus'),
        dataIndex: 'status',
        key: 'status',
        width: 130,
        render: (st: string) => <Tag color={runStatusColor(st)}>{statusLabel(st)}</Tag>,
      },
      {
        title: t('agents.workflowsRunColCheckpoints'),
        dataIndex: 'latestCheckpointId',
        key: 'latestCheckpointId',
        width: 150,
        render: (cpId: string | null) =>
          cpId ? <Typography.Text code>{cpId.slice(0, 12)}</Typography.Text> : '-',
      },
      {
        title: t('agents.workflowsRunColDuration'),
        key: 'duration',
        width: 150,
        render: (_val, row) => (
          <Space orientation="vertical" size={0}>
            <Typography.Text style={{ fontSize: 12 }}>
              {row.durationMs ? `${(row.durationMs / 1000).toFixed(1)}s` : '-'}
            </Typography.Text>
            {row.totalInputTokens || row.totalOutputTokens ? (
              <Typography.Text type="secondary" style={{ fontSize: 11 }}>
                {`${row.totalInputTokens ?? 0} / ${row.totalOutputTokens ?? 0}`}
              </Typography.Text>
            ) : null}
          </Space>
        ),
      },
      {
        title: t('agents.workflowsRunColCreated'),
        dataIndex: 'createdAtUtc',
        key: 'createdAtUtc',
        width: 170,
        render: (v: string) => formatDateTime(v),
      },
      {
        title: t('agents.workflowsColActions'),
        key: 'actions',
        width: 120,
        render: (_val, row) => (
          <Button
            size="small"
            icon={<EyeOutlined />}
            data-testid={`workflow-inspect-run-${row.id}`}
            onClick={() => handleInspectRun(row.id)}
          >
            {t('agents.workflowsRunActionInspect')}
          </Button>
        ),
      },
    ],
    // eslint-disable-next-line react-hooks/exhaustive-deps
    [formatDateTime, t],
  );

  return (
    <PageContainer
      title={t('agents.workflowsTitle')}
      subTitle={t('agents.workflowsSubtitle')}
      extra={[
        <Button key="refresh" icon={<ReloadOutlined />} onClick={handleRefresh}>
          {t('agents.workflowsRefreshBtn')}
        </Button>,
        ...(canManage
          ? [
              <Button
                key="create"
                type="primary"
                icon={<PlusOutlined />}
                data-testid="workflow-create-btn"
                onClick={handleOpenCreate}
              >
                {t('agents.workflowsCreateBtn')}
              </Button>,
            ]
          : []),
      ]}
    >
      <Card styles={{ body: { paddingTop: 8 } }}>
        <Tabs
          activeKey={activeTab}
          onChange={setActiveTab}
          items={[
            {
              key: 'templates',
              label: `${t('agents.workflowsTabTemplates')} (${workflowsQuery.data?.length ?? 0})`,
              children: (
                <Table<AgentWorkflowSummaryDto>
                  rowKey="id"
                  loading={workflowsQuery.isLoading}
                  columns={templateColumns}
                  dataSource={workflowsQuery.data ?? []}
                  pagination={false}
                />
              ),
            },
            {
              key: 'runs',
              label: `${t('agents.workflowsTabRuns')} (${runsQuery.data?.length ?? 0})`,
              children: (
                <Space orientation="vertical" size={12} style={{ width: '100%' }}>
                  <Space wrap>
                    <Select
                      allowClear
                      style={{ width: 240 }}
                      value={runWorkflowFilter}
                      onChange={setRunWorkflowFilter}
                      placeholder={t('agents.workflowsFilterWorkflowPlaceholder')}
                      data-testid="workflow-runs-filter-template"
                      options={(workflowsQuery.data ?? []).map((wf) => ({
                        value: wf.id,
                        label: wf.displayName,
                      }))}
                    />
                    <Select
                      allowClear
                      style={{ width: 190 }}
                      value={runStatusFilter}
                      onChange={setRunStatusFilter}
                      placeholder={t('agents.workflowsFilterStatusPlaceholder')}
                      data-testid="workflow-runs-filter-status"
                      options={[
                        { value: 'Queued', label: t('agents.workflowsStatusQueued') },
                        { value: 'Running', label: t('agents.workflowsStatusRunning') },
                        { value: 'WaitingApproval', label: t('agents.workflowsStatusWaitingApproval') },
                        { value: 'Completed', label: t('agents.workflowsStatusCompleted') },
                        { value: 'Failed', label: t('agents.workflowsStatusFailed') },
                        { value: 'Cancelled', label: t('agents.workflowsStatusCancelled') },
                      ]}
                    />
                  </Space>
                  <Table<AgentWorkflowRunSummaryDto>
                    rowKey="id"
                    loading={runsQuery.isLoading}
                    columns={runColumns}
                    dataSource={filteredRuns}
                    pagination={{ pageSize: 15, hideOnSinglePage: true }}
                  />
                </Space>
              ),
            },
          ]}
        />
      </Card>

      {formOpen ? (
        <AgentWorkflowFormDrawer
          key={editingWorkflow?.id ?? 'new'}
          open={formOpen}
          editingWorkflow={editingWorkflow}
          agents={catalogQuery.data?.agents ?? []}
          providers={catalogQuery.data?.providers ?? []}
          onClose={() => setFormOpen(false)}
          onSaved={async () => {
            setFormOpen(false);
            await qc.invalidateQueries({ queryKey: agentsKeys.workflows });
          }}
        />
      ) : null}

      <AgentWorkflowRunDrawer
        open={runDrawerOpen}
        startWorkflow={runDrawerWorkflow}
        runId={selectedRunId}
        providers={catalogQuery.data?.providers ?? []}
        onClose={handleCloseRunDrawer}
        onRunStarted={(started) => {
          setRunDrawerWorkflow(null);
          setSelectedRunId(started.id);
          setActiveTab('runs');
        }}
      />
    </PageContainer>
  );
};

export default AgentWorkflowsPage;
