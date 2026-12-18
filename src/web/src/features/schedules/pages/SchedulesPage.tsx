import React, { useCallback, useEffect, useMemo, useState } from 'react';
import { PageContainer } from '@ant-design/pro-components/layout';
import {
  App as AntdApp,
  Badge,
  Button,
  Form,
  Input,
  Popconfirm,
  Select,
  Space,
  Tag,
  Tooltip,
  Typography,
  type TableColumnsType,
} from 'antd';
import {
  EditOutlined,
  HistoryOutlined,
  PauseCircleOutlined,
  PlayCircleOutlined,
  PlusOutlined,
  SwapOutlined,
  ThunderboltOutlined,
} from '@ant-design/icons';
import { keepPreviousData, useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useSearchParams } from 'react-router-dom';
import { useAuth } from '@/app/providers/AuthContext';
import { useDisplayFormat } from '@/app/providers/UserPreferencesContext';
import { AdminTable } from '@/shared/components/AdminTable';
import { SearchForm } from '@/shared/components/SearchForm';
import { formatDateTime as formatDateTimeWithOptions } from '@/shared/utils/format';
import { hasTranslation, useI18n } from '@/shared/i18n';
import { schedulesApi } from '../api';
import { SCHEDULE_ACTIONS } from '../constants/buttonCodes';
import { schedulesKeys } from '../api/queryKeys';
import { ScheduleEditorDrawer } from '../components/ScheduleEditorDrawer';
import { ScheduleHandoverModal } from '../components/ScheduleHandoverModal';
import { ScheduleRunsDrawer } from '../components/ScheduleRunsDrawer';
import type { JobScheduleDto, ScheduleListQuery, ScheduleStatus } from '../types';

interface ScheduleSearchFormValues {
  keyword?: string;
  status?: ScheduleStatus | '';
  jobType?: string;
  needsHandover?: 'true' | '';
}

const STATUS_COLORS: Record<ScheduleStatus, string> = {
  Active: 'success',
  Paused: 'warning',
  Completed: 'default',
  Expired: 'default',
};

const EMPTY_SCHEDULES: JobScheduleDto[] = [];

function generateRequestKey(): string {
  if (typeof crypto !== 'undefined' && typeof crypto.randomUUID === 'function') {
    return crypto.randomUUID();
  }
  return `manual-${Date.now()}-${Math.random().toString(36).slice(2, 10)}`;
}

export const SchedulesPage: React.FC = () => {
  const { message } = AntdApp.useApp();
  const { t } = useI18n();
  const { hasPermission, hasButton } = useAuth();
  const { formatDateTime, displayConfig } = useDisplayFormat();
  const qc = useQueryClient();
  const [searchParams, setSearchParams] = useSearchParams();
  const [searchForm] = Form.useForm<ScheduleSearchFormValues>();

  const canManage =
    hasPermission(SCHEDULE_ACTIONS.manage.permission) && hasButton(SCHEDULE_ACTIONS.manage.button);
  const canRun =
    hasPermission(SCHEDULE_ACTIONS.run.permission) && hasButton(SCHEDULE_ACTIONS.run.button);

  const page = Math.min(100000, Math.max(1, Math.trunc(Number(searchParams.get('page'))) || 1));
  const pageSize = Math.min(100, Math.max(1, Math.trunc(Number(searchParams.get('pageSize'))) || 20));
  const statusParam = (searchParams.get('status') ?? '') as ScheduleStatus | '';
  const jobTypeParam = searchParams.get('jobType') ?? '';
  const keywordParam = searchParams.get('keyword') ?? '';
  const needsHandoverParam = searchParams.get('needsHandover') === 'true' ? true : undefined;

  const listQueryParams: ScheduleListQuery = useMemo(
    () => ({
      page,
      pageSize,
      status: statusParam || undefined,
      jobType: jobTypeParam || undefined,
      keyword: keywordParam || undefined,
      needsHandover: needsHandoverParam,
    }),
    [jobTypeParam, keywordParam, needsHandoverParam, page, pageSize, statusParam],
  );

  useEffect(() => {
    searchForm.setFieldsValue({
      keyword: keywordParam || undefined,
      status: statusParam || undefined,
      jobType: jobTypeParam || undefined,
      needsHandover: needsHandoverParam ? 'true' : undefined,
    });
  }, [jobTypeParam, keywordParam, needsHandoverParam, searchForm, statusParam]);

  const [editorOpen, setEditorOpen] = useState(false);
  const [editingId, setEditingId] = useState<string | null>(null);
  const [runsTarget, setRunsTarget] = useState<JobScheduleDto | null>(null);
  const [handoverTarget, setHandoverTarget] = useState<JobScheduleDto | null>(null);

  const catalogQuery = useQuery({
    queryKey: schedulesKeys.catalog,
    queryFn: ({ signal }) => schedulesApi.catalog(signal),
    staleTime: 60_000,
  });

  const listQuery = useQuery({
    queryKey: schedulesKeys.list(listQueryParams),
    queryFn: ({ signal }) => schedulesApi.list(listQueryParams, signal),
    placeholderData: keepPreviousData,
  });

  const catalog = useMemo(() => (catalogQuery.data ?? []).map((item) => {
    const key = `jobs.label.${item.jobType}`;
    return hasTranslation(key) ? { ...item, displayName: t(key) } : item;
  }), [catalogQuery.data, t]);
  const catalogByType = useMemo(
    () => new Map(catalog.map((item) => [item.jobType, item])),
    [catalog],
  );

  const pauseMutation = useMutation({
    mutationFn: (record: JobScheduleDto) =>
      schedulesApi.pause(record.id, { rowVersion: record.rowVersion }),
    onSuccess: async () => {
      message.success(t('schedules.msgPaused'));
      await qc.invalidateQueries({ queryKey: schedulesKeys.all });
    },
  });

  const resumeMutation = useMutation({
    mutationFn: (record: JobScheduleDto) =>
      schedulesApi.resume(record.id, { rowVersion: record.rowVersion }),
    onSuccess: async () => {
      message.success(t('schedules.msgResumed'));
      await qc.invalidateQueries({ queryKey: schedulesKeys.all });
    },
  });

  const runNowMutation = useMutation({
    mutationFn: (record: JobScheduleDto) =>
      schedulesApi.runNow(record.id, { requestKey: generateRequestKey() }),
    onSuccess: async () => {
      message.success(t('schedules.msgRunEnqueued'));
      await qc.invalidateQueries({ queryKey: schedulesKeys.all });
    },
  });

  const pauseMutate = pauseMutation.mutate;
  const pausePendingId = pauseMutation.isPending ? pauseMutation.variables?.id : undefined;
  const resumeMutate = resumeMutation.mutate;
  const resumePendingId = resumeMutation.isPending ? resumeMutation.variables?.id : undefined;
  const runNowMutate = runNowMutation.mutate;
  const runNowPendingId = runNowMutation.isPending ? runNowMutation.variables?.id : undefined;

  const updateSearch = (values: ScheduleSearchFormValues) => {
    const next = new URLSearchParams();
    next.set('page', '1');
    next.set('pageSize', String(pageSize));
    if (values.keyword?.trim()) next.set('keyword', values.keyword.trim());
    if (values.status) next.set('status', values.status);
    if (values.jobType) next.set('jobType', values.jobType);
    if (values.needsHandover === 'true') next.set('needsHandover', 'true');
    setSearchParams(next);
  };

  const resetSearch = () => {
    setSearchParams({ page: '1', pageSize: String(pageSize) });
  };

  const formatPauseReason = (reason: string | null | undefined) => {
    if (!reason) return null;
    const key = `schedules.pauseReason.${reason}`;
    const translated = t(key);
    return translated !== key ? translated : reason;
  };

  const columns = useMemo<TableColumnsType<JobScheduleDto>>(
    () => [
      {
        title: t('schedules.colName'),
        dataIndex: 'name',
        key: 'name',
        width: 220,
        render: (name: string, record) => (
          <Space orientation="vertical" size={2}>
            <Space size={6} wrap>
              <Typography.Text strong>{name}</Typography.Text>
              {record.needsHandover && (
                <Tag color="error" data-testid={`schedule-handover-badge-${record.id}`}>
                  {t('schedules.needsHandover')}
                </Tag>
              )}
            </Space>
            {record.pauseReason && (
              <Typography.Text type="secondary" style={{ fontSize: 12 }}>
                {formatPauseReason(record.pauseReason)}
              </Typography.Text>
            )}
          </Space>
        ),
      },
      {
        title: t('schedules.colJobType'),
        dataIndex: 'jobType',
        key: 'jobType',
        width: 200,
        render: (jobType: string, record) => {
          const item = catalogByType.get(jobType);
          return (
            <Space orientation="vertical" size={0}>
              <span>{item?.displayName ?? jobType}</span>
              <Typography.Text type="secondary" style={{ fontSize: 12 }}>
                {jobType} · v{record.payloadVersion}
              </Typography.Text>
            </Space>
          );
        },
      },
      {
        title: t('schedules.colRule'),
        key: 'rule',
        width: 185,
        render: (_, record) => (
          <Space orientation="vertical" size={2}>
            <Tag color="geekblue">{t(`schedules.kind.${record.scheduleKind}`)}</Tag>
            <Typography.Text code style={{ fontSize: 12 }}>
              {record.scheduleKind === 'Cron'
                ? record.cronExpression || '-'
                : formatDateTimeWithOptions(record.oneShotAtUtc, undefined, {
                    timezone: record.timezone,
                    dateFormat: displayConfig.dateFormat,
                  })}
            </Typography.Text>
          </Space>
        ),
      },
      {
        title: t('schedules.colTimezone'),
        dataIndex: 'timezone',
        key: 'timezone',
        width: 155,
        render: (tz: string) => <Tag color="cyan">{tz}</Tag>,
      },
      {
        title: t('schedules.colNextRun'),
        dataIndex: 'nextRunAtUtc',
        key: 'nextRunAtUtc',
        width: 220,
        render: (utc: string | null | undefined, record) => {
          if (!utc) return '-';
          const inScheduleTz = formatDateTimeWithOptions(utc, undefined, {
            timezone: record.timezone,
            dateFormat: displayConfig.dateFormat,
          });
          const inDisplayTz = formatDateTime(utc);
          return (
            <Space orientation="vertical" size={0}>
              <span>{inDisplayTz}</span>
              {record.timezone !== displayConfig.timezone && (
                <Typography.Text type="secondary" style={{ fontSize: 12 }}>
                  {t('schedules.scheduleTzPrefix')}: {inScheduleTz}
                </Typography.Text>
              )}
            </Space>
          );
        },
      },
      {
        title: t('schedules.colLastRun'),
        key: 'lastRun',
        width: 170,
        render: (_, record) =>
          record.lastRunAtUtc ? (
            <Space orientation="vertical" size={2}>
              <span>{formatDateTime(record.lastRunAtUtc)}</span>
              {record.lastRunStatus && (
                <Tag>{t(`schedules.runStatus.${record.lastRunStatus}`)}</Tag>
              )}
            </Space>
          ) : (
            '-'
          ),
      },
      {
        title: t('schedules.colOwner'),
        key: 'owner',
        width: 150,
        render: (_, record) => (
          <Space orientation="vertical" size={2}>
            <Space size={4}>
              <span>{record.ownerName || record.ownerId.slice(0, 8)}</span>
              {record.ownerActive === false && (
                <Tag color="error">{t('schedules.ownerInactive')}</Tag>
              )}
            </Space>
            <Typography.Text type="secondary" style={{ fontSize: 12 }}>
              {t(`schedules.identity.${record.executionIdentity}`)}
            </Typography.Text>
          </Space>
        ),
      },
      {
        title: t('schedules.colPolicies'),
        key: 'policies',
        width: 160,
        render: (_, record) => (
          <Space size={4} wrap>
            <Tag>{t(`schedules.overlap.${record.overlapPolicy}`)}</Tag>
            <Tag>{t(`schedules.misfire.${record.misfirePolicy}`)}</Tag>
          </Space>
        ),
      },
      {
        title: t('common.status'),
        dataIndex: 'status',
        key: 'status',
        width: 110,
        render: (status: ScheduleStatus) => (
          <Badge
            status={
              status === 'Active'
                ? 'processing'
                : status === 'Paused'
                  ? 'warning'
                  : 'default'
            }
            text={
              <Tag color={STATUS_COLORS[status]}>{t(`schedules.status.${status}`)}</Tag>
            }
          />
        ),
      },
      {
        title: t('common.actions'),
        key: 'actions',
        width: 280,
        fixed: 'right',
        render: (_, record) => (
          <Space size={4} wrap>
            <Button
              type="link"
              size="small"
              icon={<HistoryOutlined />}
              data-testid={`schedule-runs-btn-${record.id}`}
              onClick={() => setRunsTarget(record)}
            >
              {t('schedules.actionRuns')}
            </Button>

            {canRun && record.status !== 'Completed' && record.status !== 'Expired' && (
              <Popconfirm
                title={t('schedules.runNowConfirmTitle')}
                description={t('schedules.runNowConfirmDesc')}
                okText={t('common.confirm')}
                cancelText={t('common.cancel')}
                onConfirm={() => runNowMutate(record)}
              >
                <Button
                  type="link"
                  size="small"
                  icon={<ThunderboltOutlined />}
                  data-testid={`schedule-run-now-btn-${record.id}`}
                  loading={runNowPendingId === record.id}
                >
                  {t('schedules.actionRunNow')}
                </Button>
              </Popconfirm>
            )}

            {canManage && record.status === 'Active' && (
              <Popconfirm
                title={t('schedules.pauseConfirmTitle')}
                description={t('schedules.pauseConfirmDesc')}
                okText={t('common.confirm')}
                cancelText={t('common.cancel')}
                onConfirm={() => pauseMutate(record)}
              >
                <Button
                  type="link"
                  size="small"
                  icon={<PauseCircleOutlined />}
                  data-testid={`schedule-pause-btn-${record.id}`}
                  loading={pausePendingId === record.id}
                >
                  {t('schedules.actionPause')}
                </Button>
              </Popconfirm>
            )}

            {canManage && record.status === 'Paused' && (
              <Popconfirm
                title={t('schedules.resumeConfirmTitle')}
                description={t('schedules.resumeConfirmDesc')}
                okText={t('common.confirm')}
                cancelText={t('common.cancel')}
                onConfirm={() => resumeMutate(record)}
              >
                <Button
                  type="link"
                  size="small"
                  icon={<PlayCircleOutlined />}
                  disabled={record.needsHandover}
                  data-testid={`schedule-resume-btn-${record.id}`}
                  loading={resumePendingId === record.id}
                >
                  {t('schedules.actionResume')}
                </Button>
              </Popconfirm>
            )}

            {canManage && record.executionIdentity === 'Owner' && (
              <Tooltip title={record.needsHandover ? t('schedules.handoverNotice') : undefined}>
                <Button
                  type="link"
                  size="small"
                  danger={record.needsHandover}
                  icon={<SwapOutlined />}
                  data-testid={`schedule-handover-btn-${record.id}`}
                  onClick={() => setHandoverTarget(record)}
                >
                  {t('schedules.actionHandover')}
                </Button>
              </Tooltip>
            )}

            {canManage && (
              <Button
                type="link"
                size="small"
                icon={<EditOutlined />}
                data-testid={`schedule-edit-btn-${record.id}`}
                onClick={() => {
                  setEditingId(record.id);
                  setEditorOpen(true);
                }}
              >
                {t('common.edit')}
              </Button>
            )}
          </Space>
        ),
      },
    ],
    // eslint-disable-next-line react-hooks/exhaustive-deps
    [canManage, canRun, catalogByType, displayConfig.dateFormat, displayConfig.timezone, formatDateTime, pauseMutate, pausePendingId, resumeMutate, resumePendingId, runNowMutate, runNowPendingId, t],
  );

  const refetchSchedules = listQuery.refetch;
  const handleRefresh = useCallback(() => {
    void refetchSchedules();
  }, [refetchSchedules]);

  const handlePageChange = useCallback(
    (nextPage: number, nextSize: number) => {
      const next = new URLSearchParams(searchParams);
      next.set('page', String(nextPage));
      next.set('pageSize', String(nextSize));
      setSearchParams(next);
    },
    [searchParams, setSearchParams],
  );

  const handleCloseEditor = useCallback(() => {
    setEditorOpen(false);
    setEditingId(null);
  }, []);

  return (
    <PageContainer
      title={<h1>{t('schedules.title')}</h1>}
      content={t('schedules.subtitle')}
      extra={
        canManage ? (
          <Button
            type="primary"
            icon={<PlusOutlined />}
            data-testid="schedule-create-btn"
            onClick={() => {
              setEditingId(null);
              setEditorOpen(true);
            }}
          >
            {t('schedules.create')}
          </Button>
        ) : undefined
      }
    >
      <div className="page-stack" data-testid="schedules-page">
        <SearchForm<ScheduleSearchFormValues>
          form={searchForm}
          onSearch={updateSearch}
          onReset={resetSearch}
          loading={listQuery.isFetching}
          primaryFields={
            <>
              <Form.Item name="keyword" label={t('schedules.filterKeyword')}>
                <Input
                  allowClear
                  placeholder={t('schedules.filterKeywordPlaceholder')}
                  style={{ width: 200 }}
                />
              </Form.Item>
              <Form.Item name="status" label={t('schedules.filterStatus')}>
                <Select
                  allowClear
                  placeholder={t('common.all')}
                  style={{ width: 140 }}
                  options={[
                    { value: 'Active', label: t('schedules.status.Active') },
                    { value: 'Paused', label: t('schedules.status.Paused') },
                    { value: 'Completed', label: t('schedules.status.Completed') },
                    { value: 'Expired', label: t('schedules.status.Expired') },
                  ]}
                />
              </Form.Item>
              <Form.Item name="jobType" label={t('schedules.filterJobType')}>
                <Select
                  allowClear
                  placeholder={t('common.all')}
                  style={{ width: 200 }}
                  options={catalog.map((item) => ({
                    value: item.jobType,
                    label: item.displayName,
                  }))}
                />
              </Form.Item>
              <Form.Item name="needsHandover" label={t('schedules.filterNeedsHandover')}>
                <Select
                  allowClear
                  placeholder={t('common.all')}
                  style={{ width: 150 }}
                  options={[{ value: 'true', label: t('schedules.onlyNeedsHandover') }]}
                />
              </Form.Item>
            </>
          }
        />

        <AdminTable<JobScheduleDto>
          tableKey="schedules-list"
          rowKey="id"
          title={t('schedules.tableTitle')}
          columns={columns}
          dataSource={listQuery.data?.items ?? EMPTY_SCHEDULES}
          loading={listQuery.isLoading || listQuery.isFetching}
          error={listQuery.error}
          onRetry={handleRefresh}
          onRefresh={handleRefresh}
          total={listQuery.data?.total ?? 0}
          page={page}
          pageSize={pageSize}
          emptyDescription={t('schedules.empty')}
          scrollX={1680}
          onPageChange={handlePageChange}
        />

        <ScheduleEditorDrawer
          open={editorOpen}
          editingId={editingId}
          catalog={catalog}
          onClose={handleCloseEditor}
        />

        <ScheduleRunsDrawer
          schedule={runsTarget}
          canRun={canRun}
          onClose={() => setRunsTarget(null)}
        />

        <ScheduleHandoverModal
          schedule={handoverTarget}
          onClose={() => setHandoverTarget(null)}
        />
      </div>
    </PageContainer>
  );
};
