import { PageContainer } from '@ant-design/pro-components/layout';
import { ProTable, type ProColumns } from '@ant-design/pro-components/table';
import React, { useEffect, useMemo, useState } from 'react';
import {
  Button,
  DatePicker,
  Empty,
  Form,
  Progress,
  Select,
  Space,
  Tag,
} from 'antd';
import {
  CheckCircleOutlined,
  ClockCircleOutlined,
  CloseCircleOutlined,
  DashboardOutlined,
  DownloadOutlined,
  ReloadOutlined,
  RobotOutlined,
  SyncOutlined,
} from '@ant-design/icons';
import { keepPreviousData, useQuery } from '@tanstack/react-query';
import { useSearchParams } from 'react-router-dom';
import dayjs, { type Dayjs } from 'dayjs';
import { downloadProtectedFile } from '@/api/client';
import { useAuth } from '@/app/providers/AuthContext';
import { jobLabels } from '@/app/router/features';
import { useDisplayFormat } from '@/app/providers/UserPreferencesContext';
import { useAgentCopilot } from '@/shared/agent/context';
import { SearchForm } from '@/shared/components/SearchForm';
import { useResizableColumns } from '@/shared/hooks/useResizableColumns';
import { useI18n } from '@/shared/i18n';
import { jobsApi } from '../api';
import { jobsKeys } from '../api/queryKeys';
import type { BackgroundJobDto, JobsListQuery, JobStatus } from '../types';

interface JobsSearchFormValues {
  jobType?: string;
  status?: JobStatus | '';
  dateRange?: [Dayjs | null, Dayjs | null] | null;
}

const JOB_STATUS_STYLE: Record<JobStatus, { color: string; icon: React.ReactNode }> = {
  Pending: { color: 'default', icon: <ClockCircleOutlined /> },
  Running: { color: 'processing', icon: <SyncOutlined spin /> },
  Succeeded: { color: 'success', icon: <CheckCircleOutlined /> },
  Failed: { color: 'error', icon: <CloseCircleOutlined /> },
};

const JOB_TYPE_MODULE_MAP: Record<string, string> = {
  'announcements.deliver': 'announcements',
  'positions.import': 'transfers',
  'positions.export': 'transfers',
  'positions.errors': 'transfers',
  ExpenseExport: 'expenses',
  ExpenseImport: 'expenses',
};

export const JobsPage: React.FC = () => {
  const { t } = useI18n();
  const { user, isModuleEnabled, hasPermission } = useAuth();
  const copilot = useAgentCopilot();
  const canUseAgent = isModuleEnabled('agents') && hasPermission('agents.chat');
  const isSystemAdmin = Boolean(user?.roles.some((r) => r.toLowerCase() === 'systemadmin'));
  const { formatDateTime, toUtcDateRange } = useDisplayFormat();
  const [searchParams, setSearchParams] = useSearchParams();
  const [searchForm] = Form.useForm<JobsSearchFormValues>();
  const [downloadingId, setDownloadingId] = useState<string | null>(null);

  const page = Math.min(100000, Math.max(1, Math.trunc(Number(searchParams.get('page'))) || 1));
  const pageSize = Math.min(100, Math.max(1, Math.trunc(Number(searchParams.get('pageSize'))) || 20));
  const jobTypeParam = searchParams.get('jobType') ?? '';
  const statusParam = (searchParams.get('status') ?? '') as JobStatus | '';
  const startDateParam = searchParams.get('startDate') ?? '';
  const endDateParam = searchParams.get('endDate') ?? '';

  const utcRange = useMemo(
    () => toUtcDateRange(startDateParam || undefined, endDateParam || undefined),
    [endDateParam, startDateParam, toUtcDateRange],
  );

  const queryParams: JobsListQuery = useMemo(
    () => ({
      page,
      pageSize,
      jobType: jobTypeParam || undefined,
      status: statusParam || undefined,
      fromUtc: utcRange.fromUtc,
      toUtc: utcRange.toUtc,
    }),
    [jobTypeParam, page, pageSize, statusParam, utcRange.fromUtc, utcRange.toUtc],
  );

  useEffect(() => {
    searchForm.setFieldsValue({
      jobType: jobTypeParam || undefined,
      status: statusParam || undefined,
      dateRange:
        startDateParam && endDateParam
          ? [dayjs(startDateParam, 'YYYY-MM-DD'), dayjs(endDateParam, 'YYYY-MM-DD')]
          : null,
    });
  }, [endDateParam, jobTypeParam, searchForm, startDateParam, statusParam]);

  const query = useQuery({
    queryKey: jobsKeys.list(queryParams),
    queryFn: ({ signal }) =>
      jobsApi.list(page, pageSize, signal, {
        jobType: queryParams.jobType,
        status: queryParams.status,
        fromUtc: queryParams.fromUtc,
        toUtc: queryParams.toUtc,
      }),
    placeholderData: keepPreviousData,
    // Poll ONLY while there are active (Pending/Running) jobs on the current page
    refetchInterval: (q) => {
      if (typeof document !== 'undefined' && document.visibilityState === 'hidden') return false;
      const hasActive = q.state.data?.items.some(
        (j) => j.status === 'Pending' || j.status === 'Running',
      );
      return hasActive ? 5_000 : false;
    },
  });

  const handleDownload = async (job: BackgroundJobDto) => {
    setDownloadingId(job.id);
    try {
      await downloadProtectedFile(
        jobsApi.getResultDownloadUrl(job.id),
        `job-${job.id.slice(0, 8)}.csv`,
      );
    } catch {
      // Global API client callbacks display structured ProblemDetails errors
    } finally {
      setDownloadingId(null);
    }
  };

  const resolveJobTypeLabel = (jobType: string): string | null => {
    const key = `jobs.label.${jobType}`;
    const translated = t(key);
    if (translated !== key) return translated;
    return jobLabels.get(jobType) ?? null;
  };

  const jobTypeOptions = useMemo(
    () =>
      [...jobLabels.keys()].map((key) => ({
        value: key,
        label: resolveJobTypeLabel(key) ?? key,
      })),
    // eslint-disable-next-line react-hooks/exhaustive-deps
    [t],
  );

  const handleSearch = (values: JobsSearchFormValues) => {
    const next = new URLSearchParams();
    next.set('page', '1');
    next.set('pageSize', String(pageSize));
    if (values.jobType) next.set('jobType', values.jobType);
    if (values.status) next.set('status', values.status);
    if (values.dateRange?.[0]) next.set('startDate', values.dateRange[0].format('YYYY-MM-DD'));
    if (values.dateRange?.[1]) next.set('endDate', values.dateRange[1].format('YYYY-MM-DD'));
    setSearchParams(next);
  };

  const handleReset = () => {
    setSearchParams({ page: '1', pageSize: String(pageSize) });
  };

  const columns = useMemo<ProColumns<BackgroundJobDto>[]>(
    () => [
      {
        title: t('jobs.colType'),
        dataIndex: 'jobType',
        key: 'jobType',
        width: 240,
        render: (_, { jobType }) => {
          const label = resolveJobTypeLabel(jobType);
          const ownerModule = JOB_TYPE_MODULE_MAP[jobType];
          const moduleDisabled = ownerModule ? !isModuleEnabled(ownerModule) : false;

          return (
            <Space size={4} wrap>
              <span>{label ?? jobType}</span>
              {!label && <Tag color="default">{t('jobs.unloadedModule')}</Tag>}
              {moduleDisabled && <Tag color="warning">{t('jobs.moduleDisabledTag')}</Tag>}
            </Space>
          );
        },
      },
      {
        title: t('common.status'),
        dataIndex: 'status',
        key: 'status',
        width: 120,
        render: (_, { status }) => {
          const meta = JOB_STATUS_STYLE[status] ?? { color: 'default', icon: null };
          return (
            <Tag icon={meta.icon} color={meta.color}>
              {t(`jobs.status.${status}`)}
            </Tag>
          );
        },
      },
      {
        title: t('jobs.colProgress'),
        dataIndex: 'progress',
        key: 'progress',
        width: 160,
        render: (_, r) => (
          <Progress
            percent={r.progress}
            size="small"
            status={r.status === 'Failed' ? 'exception' : r.status === 'Succeeded' ? 'success' : 'active'}
          />
        ),
      },
      {
        title: t('jobs.colError'),
        dataIndex: 'errorMessage',
        key: 'errorMessage',
        ellipsis: true,
      },
      {
        title: t('common.createdAt'),
        dataIndex: 'createdAtUtc',
        key: 'createdAtUtc',
        width: 180,
        render: (_, record) => formatDateTime(record.createdAtUtc),
      },
      {
        title: t('common.actions'),
        key: 'actions',
        width: 180,
        fixed: 'right',
        render: (_, record) => (
          <Space size="small">
            {record.status === 'Succeeded' && record.resultFileId && record.canDownloadResult && (
              <Button
                type="link"
                size="small"
                icon={<DownloadOutlined />}
                loading={downloadingId === record.id}
                onClick={() => void handleDownload(record)}
              >
                {t('jobs.downloadResult')}
              </Button>
            )}
            {record.status === 'Failed' && canUseAgent && copilot && (
              <Button
                type="link"
                size="small"
                icon={<RobotOutlined />}
                data-testid={`job-diagnose-ai-btn-${record.id}`}
                onClick={() => {
                  const typeLabel = resolveJobTypeLabel(record.jobType) ?? record.jobType;
                  copilot.openCopilot({
                    agentSlug: 'ops-troubleshooter',
                    prompt: t('jobs.aiDiagnosePrompt', {
                      id: record.id,
                      type: typeLabel,
                      error: record.errorMessage ?? '-',
                    }),
                    autoSend: false,
                    contextOverride: {
                      moduleKey: 'jobs',
                      routePath: '/jobs',
                      entityType: 'BackgroundJob',
                      entityId: record.id,
                      title: typeLabel,
                    },
                  });
                }}
              >
                {t('jobs.actionDiagnoseWithAi')}
              </Button>
            )}
          </Space>
        ),
      },
    ],
    // eslint-disable-next-line react-hooks/exhaustive-deps
    [canUseAgent, copilot, downloadingId, formatDateTime, isModuleEnabled, t],
  );

  const { columns: resizableColumns, components: tableComponents } = useResizableColumns(columns, {
    tableKey: 'jobs.list',
  });

  return (
    <PageContainer
      title={<h1>{t('jobs.title')}</h1>}
      content={t('jobs.subtitle')}
      extra={
        <Space>
          {isSystemAdmin && (
            <Button
              icon={<DashboardOutlined />}
              href="/hangfire"
              target="_blank"
              rel="noopener noreferrer"
              data-testid="jobs-hangfire-dashboard-btn"
            >
              {t('jobs.openHangfireDashboard')}
            </Button>
          )}
          <Button
            icon={<ReloadOutlined />}
            onClick={() => void query.refetch()}
            loading={query.isFetching}
          >
            {t('common.refresh')}
          </Button>
        </Space>
      }
    >
      <div className="page-stack" data-testid="jobs-page">
        <SearchForm<JobsSearchFormValues>
          form={searchForm}
          onSearch={handleSearch}
          onReset={handleReset}
          loading={query.isFetching}
          primaryFields={
            <>
              <Form.Item name="jobType" label={t('jobs.filterType')}>
                <Select
                  allowClear
                  placeholder={t('common.all')}
                  style={{ width: 200 }}
                  options={jobTypeOptions}
                />
              </Form.Item>
              <Form.Item name="status" label={t('jobs.filterStatus')}>
                <Select
                  allowClear
                  placeholder={t('common.all')}
                  style={{ width: 140 }}
                  options={[
                    { value: 'Pending', label: t('jobs.status.Pending') },
                    { value: 'Running', label: t('jobs.status.Running') },
                    { value: 'Succeeded', label: t('jobs.status.Succeeded') },
                    { value: 'Failed', label: t('jobs.status.Failed') },
                  ]}
                />
              </Form.Item>
              <Form.Item name="dateRange" label={t('jobs.filterDateRange')}>
                <DatePicker.RangePicker allowClear />
              </Form.Item>
            </>
          }
        />

        <ProTable<BackgroundJobDto>
          headerTitle={t('jobs.tableTitle')}
          search={false}
          options={{
            reload: () => void query.refetch(),
            density: true,
            setting: true,
          }}
          rowKey="id"
          columns={resizableColumns}
          components={tableComponents}
          dataSource={query.data?.items ?? []}
          loading={query.isLoading || query.isFetching}
          scroll={{ x: 980 }}
          locale={{ emptyText: <Empty description={t('jobs.empty')} /> }}
          pagination={{
            current: page,
            pageSize,
            total: query.data?.total ?? 0,
            showSizeChanger: true,
            pageSizeOptions: ['10', '20', '50', '100'],
            showTotal: (total) => t('jobs.total', { total }),
            onChange: (p, ps) => {
              const next = new URLSearchParams(searchParams);
              next.set('page', String(p));
              next.set('pageSize', String(ps));
              setSearchParams(next);
            },
          }}
        />
      </div>
    </PageContainer>
  );
};
