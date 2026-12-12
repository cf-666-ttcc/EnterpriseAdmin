import React, { useState } from 'react';
import {
  Alert,
  App as AntdApp,
  Button,
  Empty,
  Form,
  Input,
  Modal,
  Popconfirm,
  Space,
  Table,
  Typography,
} from 'antd';
import type { ColumnsType, TablePaginationConfig } from 'antd/es/table';
import { CheckOutlined, CloseOutlined, EyeOutlined, ReloadOutlined } from '@ant-design/icons';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { Link, useSearchParams } from 'react-router-dom';
import { expenseApi } from '@/api/endpoints';
import { ApiError } from '@/api/client';
import type { ExpenseRequestDto } from '@/api/types';
import { formatCurrency, formatDateTime } from '@/shared/format';
import { StatusTag } from '@/shared/StatusTag';

export const PendingApprovalPage: React.FC = () => {
  const [searchParams, setSearchParams] = useSearchParams();
  const { message } = AntdApp.useApp();
  const qc = useQueryClient();

  const [rejectTarget, setRejectTarget] = useState<ExpenseRequestDto | null>(null);
  const [rejectForm] = Form.useForm<{ reason: string }>();

  const page = Math.max(1, Number(searchParams.get('page')) || 1);
  const pageSize = Math.min(100, Math.max(1, Number(searchParams.get('pageSize')) || 20));

  const queryParams = {
    page,
    pageSize,
    pendingApproval: true,
    status: 'PendingApproval' as const,
    sortBy: 'createdAt' as const,
    sortDir: 'asc' as const,
  };

  const { data, isLoading, isError, error, refetch, isFetching } = useQuery({
    queryKey: ['expenses', 'pending', queryParams],
    queryFn: ({ signal }) => expenseApi.list(queryParams, signal),
  });

  const invalidateAll = async () => {
    await Promise.all([
      qc.invalidateQueries({ queryKey: ['expenses'] }),
      qc.invalidateQueries({ queryKey: ['dashboard'] }),
    ]);
  };

  const approveMutation = useMutation({
    mutationFn: (record: ExpenseRequestDto) =>
      expenseApi.approve(record.id, { rowVersion: record.rowVersion }),
    onSuccess: async () => {
      message.success('已审批通过');
      await invalidateAll();
    },
    onError: (err) => {
      if (err instanceof ApiError && err.status === 409) {
        void invalidateAll();
      }
    },
  });

  const rejectMutation = useMutation({
    mutationFn: ({ record, reason }: { record: ExpenseRequestDto; reason: string }) =>
      expenseApi.reject(record.id, { rowVersion: record.rowVersion, reason }),
    onSuccess: async () => {
      message.success('已驳回该费用申请');
      setRejectTarget(null);
      rejectForm.resetFields();
      await invalidateAll();
    },
    onError: (err) => {
      if (err instanceof ApiError && err.status === 409) {
        setRejectTarget(null);
        void invalidateAll();
      }
    },
  });

  const handleTableChange = (pagination: TablePaginationConfig) => {
    const next = new URLSearchParams(searchParams);
    next.set('page', String(pagination.current ?? 1));
    next.set('pageSize', String(pagination.pageSize ?? 20));
    setSearchParams(next, { replace: true });
  };

  const handleRejectOk = async () => {
    if (!rejectTarget) return;
    const values = await rejectForm.validateFields();
    rejectMutation.mutate({ record: rejectTarget, reason: values.reason.trim() });
  };

  const columns: ColumnsType<ExpenseRequestDto> = [
    {
      title: '申请人',
      dataIndex: 'applicantName',
      key: 'applicantName',
      width: 130,
    },
    {
      title: '提交部门',
      dataIndex: 'departmentNameSnapshot',
      key: 'departmentNameSnapshot',
      width: 140,
    },
    {
      title: '申请金额',
      dataIndex: 'amount',
      key: 'amount',
      width: 150,
      align: 'right',
      render: (_, record) => (
        <Typography.Text strong>{formatCurrency(record.amount, record.currency)}</Typography.Text>
      ),
    },
    {
      title: '申请事由',
      dataIndex: 'reason',
      key: 'reason',
      ellipsis: true,
    },
    {
      title: '状态',
      dataIndex: 'status',
      key: 'status',
      width: 110,
      render: () => <StatusTag status="PendingApproval" />,
    },
    {
      title: '提交时间',
      dataIndex: 'submittedAtUtc',
      key: 'submittedAtUtc',
      width: 180,
      render: (val: string | null | undefined, record) =>
        formatDateTime(val ?? record.updatedAtUtc),
    },
    {
      title: '操作',
      key: 'actions',
      width: 220,
      fixed: 'right',
      render: (_, record) => (
        <Space size="small">
          <Link to={`/expenses/${record.id}`}>
            <Button type="link" size="small" icon={<EyeOutlined />}>
              查看
            </Button>
          </Link>
          <Popconfirm
            title="确认审批通过？"
            description={`金额：${formatCurrency(record.amount, record.currency)}`}
            onConfirm={() => approveMutation.mutate(record)}
            okText="通过"
            cancelText="取消"
          >
            <Button
              type="link"
              size="small"
              icon={<CheckOutlined />}
              loading={approveMutation.isPending && approveMutation.variables?.id === record.id}
            >
              通过
            </Button>
          </Popconfirm>
          <Button
            type="link"
            danger
            size="small"
            icon={<CloseOutlined />}
            onClick={() => setRejectTarget(record)}
          >
            驳回
          </Button>
        </Space>
      ),
    },
  ];

  return (
    <Space direction="vertical" size="middle" style={{ width: '100%' }}>
      <div
        style={{
          display: 'flex',
          justifyContent: 'space-between',
          alignItems: 'center',
          flexWrap: 'wrap',
          gap: 12,
        }}
      >
        <div>
          <Typography.Title level={4} style={{ margin: 0 }}>
            待我审批
          </Typography.Title>
          <Typography.Text type="secondary">
            仅展示您审批授权范围内且非本人提交的待审批单据
          </Typography.Text>
        </div>
        <Button icon={<ReloadOutlined />} onClick={() => void refetch()} loading={isFetching}>
          刷新队列
        </Button>
      </div>

      {isError && (
        <Alert
          type="error"
          showIcon
          message="待审批列表加载失败"
          description={error instanceof Error ? error.message : '请稍后重试'}
          action={
            <Button size="small" onClick={() => void refetch()}>
              重试
            </Button>
          }
        />
      )}

      <Table<ExpenseRequestDto>
        rowKey="id"
        columns={columns}
        dataSource={data?.items ?? []}
        loading={isLoading}
        scroll={{ x: 960 }}
        locale={{
          emptyText: <Empty description="当前没有待您审批的费用申请" />,
        }}
        pagination={{
          current: data?.page ?? page,
          pageSize: data?.pageSize ?? pageSize,
          total: data?.total ?? 0,
          showSizeChanger: true,
          pageSizeOptions: ['10', '20', '50', '100'],
          showTotal: (total) => `共 ${total} 条待审批`,
        }}
        onChange={handleTableChange}
      />

      <Modal
        title="驳回费用申请"
        open={Boolean(rejectTarget)}
        onOk={handleRejectOk}
        onCancel={() => {
          setRejectTarget(null);
          rejectForm.resetFields();
        }}
        confirmLoading={rejectMutation.isPending}
        okText="确认驳回"
        okButtonProps={{ danger: true }}
        cancelText="取消"
        destroyOnClose
      >
        {rejectTarget && (
          <div style={{ marginBottom: 12 }}>
            <Typography.Text type="secondary">
              申请人：{rejectTarget.applicantName} · 金额：
              {formatCurrency(rejectTarget.amount, rejectTarget.currency)}
            </Typography.Text>
          </div>
        )}
        <Form<{ reason: string }> form={rejectForm} layout="vertical">
          <Form.Item
            label="驳回原因"
            name="reason"
            rules={[
              { required: true, message: '驳回申请必须填写原因' },
              { min: 2, message: '驳回原因至少 2 个字符' },
              { max: 500, message: '驳回原因不能超过 500 个字符' },
            ]}
          >
            <Input.TextArea rows={4} showCount maxLength={500} placeholder="请填写驳回原因" />
          </Form.Item>
        </Form>
      </Modal>
    </Space>
  );
};
