import { PageContainer } from '@ant-design/pro-components/layout';
import { ProTable, type ProColumns } from '@ant-design/pro-components/table';
import React, { useEffect, useMemo, useState } from 'react';
import {
  Alert,
  App as AntdApp,
  Button,
  DatePicker,
  Empty,
  Form,
  Progress,
  Select,
  Space,
  Tag,
  Typography,
} from 'antd';
import {
  CheckCircleOutlined,
  ClockCircleOutlined,
  CloseCircleOutlined,
  DownloadOutlined,
  RedoOutlined,
  ReloadOutlined,
  SyncOutlined,
} from '@ant-design/icons';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useSearchParams } from 'react-router-dom';
import dayjs, { type Dayjs } from 'dayjs';
import { downloadProtectedFile } from '@/api/client';
import { useAuth } from '@/app/AuthContext';
import { jobLabels } from '@/app/features';
import { useDisplayFormat } from '@/app/UserPreferencesContext';
import { SearchForm } from '@/shared/components/SearchForm';
import { formatApiErrorDescription } from '@/shared/formErrors';
import { useI18n } from '@/shared/i18n';
import { jobsApi } from './api';
import { jobsKeys } from './queryKeys';
import type { BackgroundJobDto, JobsListQuery, JobStatus } from './types';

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
  'announcements.scheduled_publish': 'announcements',
  'positions.import': 'transfers',
  'positions.export': 'transfers',
  'positions.errors': 'transfers',
  'transfers.scheduled_positions_export': 'transfers',
  'jobs.file_cleanup': 'files',
};

export const JobsPage: React.FC = () => {
  const { t } = useI18n();
  const { isModuleEnabled } = useAuth();
  const { formatDateTime, toUtcDateRange } = useDisplayFormat();
  const [searchParams, setSearchParams] = useSearchParams();
  const [searchForm] = Form.useForm<JobsSearchFormValues>();
  const [downloadingId, setDownloadingId] = useState<string | null>(null);
  const { message } = AntdApp.useApp();
  const qc = useQueryClient();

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
    // Poll ONLY while there are active (Pending/Running) jobs on the current page
    refetchInterval: (q) => {
      const hasActive = q.state.data?.items.some(
        (j) => j.status === 'Pending' || j.status === 'Running',
      );
      return hasActive ? 5_000 : false;
    },
  });

  const retryMutation = useMutation({
    mutationFn: (id: string) => jobsApi.retry(id),
    onSuccess: async () => {
      message.success(t('jobs.retrySuccess'));
      await qc.invalidateQueries({ queryKey: jobsKeys.all });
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
        title: t('jobs.colAttempts'),
        key: 'attempts',
        width: 100,
        render: (_, r) => `${r.attempts} / ${r.maxAttempts}`,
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
            {record.status === 'Failed' && record.canRetry && (
              <Button
                type="link"
                size="small"
                icon={<RedoOutlined />}
                loading={retryMutation.isPending && retryMutation.variables === record.id}
                onClick={() => retryMutation.mutate(record.id)}
              >
                {t('common.retry')}
              </Button>
            )}
            {record.status === 'Failed' && !record.canRetry && (
              <Typography.Text type="secondary">{t('jobs.cannotRetry')}</Typography.Text>
            )}
          </Space>
        ),
      },
    ],
    // eslint-disable-next-line react-hooks/exhaustive-deps
    [downloadingId, formatDateTime, isModuleEnabled, retryMutation, t],
  );

  return (
    <PageContainer
      title={<h1>{t('jobs.title')}</h1>}
      content={t('jobs.subtitle')}
      extra={
        <Button
          icon={<ReloadOutlined />}
          onClick={() => void query.refetch()}
          loading={query.isFetching}
        >
          {t('common.refresh')}
        </Button>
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

        {query.isError && (
          <Alert
            type="error"
            showIcon
            title={t('jobs.loadError')}
            description={formatApiErrorDescription(query.error)}
            action={
              <Button size="small" onClick={() => void query.refetch()}>
                {t('common.retry')}
              </Button>
            }
          />
        )}

        <ProTable<BackgroundJobDto>
          headerTitle={t('jobs.tableTitle')}
          search={false}
          options={{
            reload: () => void query.refetch(),
            density: true,
            setting: true,
          }}
          rowKey="id"
          columns={columns}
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
