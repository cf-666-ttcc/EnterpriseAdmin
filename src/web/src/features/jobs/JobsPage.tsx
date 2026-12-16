import { PageContainer } from '@ant-design/pro-components/layout';
import { ProTable, type ProColumns } from '@ant-design/pro-components/table';
import React, { useMemo, useState } from 'react';
import {
  Alert,
  App as AntdApp,
  Button,
  Empty,
  Progress,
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
import { downloadProtectedFile } from '@/api/client';
import { jobLabels } from '@/app/features';
import { jobsApi } from './api';
import type { BackgroundJobDto, JobStatus } from './types';
import { useDisplayFormat } from '@/app/UserPreferencesContext';
import { formatApiErrorDescription } from '@/shared/formErrors';
import { jobsKeys } from './queryKeys';

const JOB_STATUS_META: Record<JobStatus, { label: string; color: string; icon: React.ReactNode }> = {
  Pending: { label: '排队中', color: 'default', icon: <ClockCircleOutlined /> },
  Running: { label: '执行中', color: 'processing', icon: <SyncOutlined spin /> },
  Succeeded: { label: '已完成', color: 'success', icon: <CheckCircleOutlined /> },
  Failed: { label: '失败', color: 'error', icon: <CloseCircleOutlined /> },
};

export const JobsPage: React.FC = () => {
  const { formatDateTime } = useDisplayFormat();
  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState(20);
  const [downloadingId, setDownloadingId] = useState<string | null>(null);
  const { message } = AntdApp.useApp();
  const qc = useQueryClient();

  const query = useQuery({
    queryKey: jobsKeys.list(page, pageSize),
    queryFn: ({ signal }) => jobsApi.list(page, pageSize, signal),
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
      message.success('任务已重新入队');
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

  const columns = useMemo<ProColumns<BackgroundJobDto>[]>(
    () => [
      {
        title: '任务类型',
        dataIndex: 'jobType',
        key: 'jobType',
        width: 210,
        render: (_, { jobType }) => {
          const label = jobLabels.get(jobType);
          return label ?? (
            <Space size={4}>
              <span>{jobType}</span>
              <Tag color="default">未装入模块</Tag>
            </Space>
          );
        },
      },
      {
        title: '状态',
        dataIndex: 'status',
        key: 'status',
        width: 120,
        render: (_, { status }) => {
          const meta = JOB_STATUS_META[status] ?? { label: status, color: 'default', icon: null };
          return (
            <Tag icon={meta.icon} color={meta.color}>
              {meta.label}
            </Tag>
          );
        },
      },
      {
        title: '进度',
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
        title: '尝试次数',
        key: 'attempts',
        width: 100,
        render: (_, r) => `${r.attempts} / ${r.maxAttempts}`,
      },
      {
        title: '错误信息',
        dataIndex: 'errorMessage',
        key: 'errorMessage',
        ellipsis: true,
      },
      {
        title: '创建时间',
        dataIndex: 'createdAtUtc',
        key: 'createdAtUtc',
        width: 180,
        render: (_, record) => formatDateTime(record.createdAtUtc),
      },
      {
        title: '操作',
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
                下载结果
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
                重试
              </Button>
            )}
            {record.status === 'Failed' && !record.canRetry && (
              <Typography.Text type="secondary">不可重试</Typography.Text>
            )}
          </Space>
        ),
      },
    ],
    [downloadingId, formatDateTime, retryMutation],
  );

  return (
    <PageContainer
      title={<h1>任务中心</h1>}
      content="仅展示本人发起的异步导入/导出任务；下载结果时将实时复核当前权限"
      extra={
        <Button icon={<ReloadOutlined />} onClick={() => void query.refetch()} loading={query.isFetching}>
          刷新
        </Button>
      }
    >
      <div className="page-stack">
        {query.isError && (
          <Alert
            type="error"
            showIcon
            title="任务列表加载失败"
            description={formatApiErrorDescription(query.error)}
            action={
              <Button size="small" onClick={() => void query.refetch()}>
                重试
              </Button>
            }
          />
        )}

        <ProTable<BackgroundJobDto>
          headerTitle="任务记录"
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
          scroll={{ x: 960 }}
          locale={{ emptyText: <Empty description="暂无后台任务" /> }}
          pagination={{
            current: page,
            pageSize,
            total: query.data?.total ?? 0,
            showSizeChanger: true,
            pageSizeOptions: ['10', '20', '50', '100'],
            showTotal: (t) => `共 ${t} 个任务`,
            onChange: (p, ps) => {
              setPage(p);
              setPageSize(ps);
            },
          }}
        />
      </div>
    </PageContainer>
  );
};
