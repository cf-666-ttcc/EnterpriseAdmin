import { ProTable, type ProColumns } from '@ant-design/pro-components/table';
import { PageContainer } from '@ant-design/pro-components/layout';
import React, { useMemo, useState } from 'react';
import {
  Alert,
  App as AntdApp,
  Button,
  Empty,
  Popconfirm,
  Space,
  Typography,
} from 'antd';
import type { TablePaginationConfig } from 'antd/es/table';
import { CheckOutlined, CloseOutlined, EyeOutlined, ReloadOutlined } from '@ant-design/icons';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { Link, useSearchParams } from 'react-router-dom';
import { expenseApi } from './api';
import { ApiError } from '@/api/client';
import type { ExpenseRequestDto } from './types';
import { useAuth } from '@/app/AuthContext';
import { BUTTON_CODES } from './buttonCodes';
import { formatCurrency, formatDateTime } from '@/shared/format';
import { formatApiErrorDescription } from '@/shared/formErrors';
import { expensesKeys } from './queryKeys';
import { dashboardKeys } from '@/features/dashboard/queryKeys';
import { RejectExpenseModal } from './RejectExpenseModal';
import { StatusTag } from './StatusTag';

export const PendingApprovalPage: React.FC = () => {
  const [searchParams, setSearchParams] = useSearchParams();
  const { hasPermission, hasButton } = useAuth();
  const { message } = AntdApp.useApp();
  const qc = useQueryClient();

  const canApprove = hasPermission('expenses.approve') && hasButton(BUTTON_CODES.EXPENSES_APPROVE);
  const canReject = hasPermission('expenses.approve') && hasButton(BUTTON_CODES.EXPENSES_REJECT);

  const [rejectTarget, setRejectTarget] = useState<ExpenseRequestDto | null>(null);

  const page = Math.max(1, Number(searchParams.get('page')) || 1);
  const pageSize = Math.min(100, Math.max(1, Number(searchParams.get('pageSize')) || 20));

  const queryParams = useMemo(
    () => ({
      page,
      pageSize,
      pendingApproval: true,
      status: 'PendingApproval' as const,
      sortBy: 'createdAt' as const,
      sortDir: 'asc' as const,
    }),
    [page, pageSize],
  );

  const { data, isLoading, isError, error, refetch, isFetching } = useQuery({
    queryKey: expensesKeys.pending(queryParams),
    queryFn: ({ signal }) => expenseApi.list(queryParams, signal),
  });

  const invalidateAll = async () => {
    await Promise.all([
      qc.invalidateQueries({ queryKey: expensesKeys.all }),
      qc.invalidateQueries({ queryKey: dashboardKeys.all }),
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

  const columns = useMemo<ProColumns<ExpenseRequestDto>[]>(
    () => [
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
        render: (_, record) => <StatusTag status={record.status} />,
      },
      {
        title: '提交时间',
        dataIndex: 'submittedAtUtc',
        key: 'submittedAtUtc',
        width: 180,
        render: (_, record) => formatDateTime(record.submittedAtUtc ?? record.updatedAtUtc),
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
            {canApprove && (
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
            )}
            {canReject && (
              <Button
                type="link"
                danger
                size="small"
                icon={<CloseOutlined />}
                onClick={() => setRejectTarget(record)}
              >
                驳回
              </Button>
            )}
          </Space>
        ),
      },
    ],
    [approveMutation, canApprove, canReject],
  );

  return (
    <PageContainer
      title={<h1>待我审批</h1>}
      content="仅展示您审批授权范围内且非本人提交的待审批单据"
      extra={
        <Button icon={<ReloadOutlined />} onClick={() => void refetch()} loading={isFetching}>
          刷新队列
        </Button>
      }
    >
      <div className="page-stack">
        {isError && (
          <Alert
            type="error"
            showIcon
            title="待审批列表加载失败"
            description={formatApiErrorDescription(error)}
            action={
              <Button size="small" onClick={() => void refetch()}>
                重试
              </Button>
            }
          />
        )}

        <ProTable<ExpenseRequestDto>
          headerTitle="待审批申请"
          search={false}
          options={{
            reload: () => void refetch(),
            density: true,
            setting: true,
          }}
          rowKey="id"
          columns={columns}
          dataSource={data?.items ?? []}
          loading={isLoading || isFetching}
          scroll={{ x: 1100 }}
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

        <RejectExpenseModal
          open={Boolean(rejectTarget)}
          target={rejectTarget}
          confirmLoading={rejectMutation.isPending}
          onCancel={() => setRejectTarget(null)}
          onConfirm={(reason) => {
            if (rejectTarget) {
              rejectMutation.mutate({ record: rejectTarget, reason });
            }
          }}
        />
      </div>
    </PageContainer>
  );
};
