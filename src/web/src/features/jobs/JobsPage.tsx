import React, { useState } from 'react';
import {
  Alert,
  App as AntdApp,
  Button,
  Empty,
  Progress,
  Space,
  Table,
  Tag,
  Typography,
} from 'antd';
import type { ColumnsType } from 'antd/es/table';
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
import { jobsApi } from '@/api/endpoints';
import type { BackgroundJobDto, JobStatus } from '@/api/types';
import { formatDateTime } from '@/shared/format';

const JOB_STATUS_META: Record<JobStatus, { label: string; color: string; icon: React.ReactNode }> = {
  Pending: { label: '排队中', color: 'default', icon: <ClockCircleOutlined /> },
  Running: { label: '执行中', color: 'processing', icon: <SyncOutlined spin /> },
  Succeeded: { label: '已完成', color: 'success', icon: <CheckCircleOutlined /> },
  Failed: { label: '失败', color: 'error', icon: <CloseCircleOutlined /> },
};

export const JobsPage: React.FC = () => {
  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState(20);
  const { message } = AntdApp.useApp();
  const qc = useQueryClient();

  const query = useQuery({
    queryKey: ['jobs', { page, pageSize }],
    queryFn: ({ signal }) => jobsApi.list(page, pageSize, signal),
    refetchInterval: 10_000,
  });

  const retryMutation = useMutation({
    mutationFn: (id: string) => jobsApi.retry(id),
    onSuccess: async () => {
      message.success('任务已重新入队');
      await qc.invalidateQueries({ queryKey: ['jobs'] });
    },
  });

  const columns: ColumnsType<BackgroundJobDto> = [
    { title: '任务类型', dataIndex: 'jobType', key: 'jobType', width: 180 },
    {
      title: '状态',
      dataIndex: 'status',
      key: 'status',
      width: 120,
      render: (status: JobStatus) => {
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
      render: (p: number, r) => (
        <Progress
          percent={p}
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
      render: (v) => v || '-',
    },
    {
      title: '创建时间',
      dataIndex: 'createdAtUtc',
      key: 'createdAtUtc',
      width: 180,
      render: (v: string) => formatDateTime(v),
    },
    {
      title: '操作',
      key: 'actions',
      width: 180,
      fixed: 'right',
      render: (_, record) => (
        <Space size="small">
          {record.status === 'Succeeded' && record.resultFileId && (
            <Button
              type="link"
              size="small"
              icon={<DownloadOutlined />}
              href={jobsApi.getResultDownloadUrl(record.id)}
              target="_blank"
              rel="noopener noreferrer"
            >
              下载结果
            </Button>
          )}
          {record.status === 'Failed' && (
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
        </Space>
      ),
    },
  ];

  return (
    <Space direction="vertical" size="middle" style={{ width: '100%' }}>
      <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', flexWrap: 'wrap', gap: 12 }}>
        <div>
          <Typography.Title level={4} style={{ margin: 0 }}>
            任务中心
          </Typography.Title>
          <Typography.Text type="secondary">
            仅展示本人发起的异步导入/导出任务；下载结果时将实时复核当前权限
          </Typography.Text>
        </div>
        <Button icon={<ReloadOutlined />} onClick={() => void query.refetch()} loading={query.isFetching}>
          刷新
        </Button>
      </div>

      {query.isError && (
        <Alert
          type="error"
          showIcon
          message="任务列表加载失败"
          description={query.error instanceof Error ? query.error.message : '请稍后重试'}
        />
      )}

      <Table<BackgroundJobDto>
        rowKey="id"
        columns={columns}
        dataSource={query.data?.items ?? []}
        loading={query.isLoading}
        scroll={{ x: 960 }}
        locale={{ emptyText: <Empty description="暂无后台任务" /> }}
        pagination={{
          current: page,
          pageSize,
          total: query.data?.total ?? 0,
          showSizeChanger: true,
          showTotal: (t) => `共 ${t} 个任务`,
          onChange: (p, ps) => {
            setPage(p);
            setPageSize(ps);
          },
        }}
      />
    </Space>
  );
};
