import { ProTable, type ProColumns } from '@ant-design/pro-components/table';
import { PageContainer } from '@ant-design/pro-components/layout';
import React, { useMemo, useState } from 'react';
import {
  App as AntdApp,
  Button,
  Empty,
  Popconfirm,
  Space,
  Typography,
} from 'antd';
import type { TablePaginationConfig } from 'antd/es/table';
import { CheckOutlined, CloseOutlined, EyeOutlined, ReloadOutlined } from '@ant-design/icons';
import { keepPreviousData, useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { Link, useSearchParams } from 'react-router-dom';
import { expenseApi } from '../api';
import { ApiError } from '@/api/client';
import type { ExpenseRequestDto } from '../types';
import { useAuthAccess } from '@/app/providers/AuthContext';
import { BUTTON_CODES } from '../constants/buttonCodes';
import { formatCurrency, formatDateTime } from '@/shared/utils/format';
import { useI18n } from '@/shared/i18n';
import { useResizableColumns } from '@/shared/hooks/useResizableColumns';
import { expensesKeys } from '../api/queryKeys';
import { dashboardKeys } from '../api/dashboard';
import { RejectExpenseModal } from '../components/RejectExpenseModal';
import { StatusTag } from '../components/StatusTag';

export const PendingApprovalPage: React.FC = () => {
  const { t } = useI18n();
  const [searchParams, setSearchParams] = useSearchParams();
  const { hasPermission, hasButton } = useAuthAccess();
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

  const { data, isLoading, refetch, isFetching } = useQuery({
    queryKey: expensesKeys.pending(queryParams),
    queryFn: ({ signal }) => expenseApi.list(queryParams, signal),
    placeholderData: keepPreviousData,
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
      message.success(t('expenses.message.approved'));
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
      message.success(t('expenses.message.rejected'));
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

  const approveExpense = approveMutation.mutate;
  const approvePendingId = approveMutation.isPending ? approveMutation.variables?.id : undefined;

  const handleTableChange = (pagination: TablePaginationConfig) => {
    const next = new URLSearchParams(searchParams);
    next.set('page', String(pagination.current ?? 1));
    next.set('pageSize', String(pagination.pageSize ?? 20));
    setSearchParams(next, { replace: true });
  };

  const columns = useMemo<ProColumns<ExpenseRequestDto>[]>(
    () => [
      {
        title: t('expenses.field.applicant'),
        dataIndex: 'applicantName',
        key: 'applicantName',
        width: 130,
      },
      {
        title: t('expenses.field.department'),
        dataIndex: 'departmentNameSnapshot',
        key: 'departmentNameSnapshot',
        width: 140,
      },
      {
        title: t('expenses.field.amount'),
        dataIndex: 'amount',
        key: 'amount',
        width: 150,
        align: 'right',
        render: (_, record) => (
          <Typography.Text strong>{formatCurrency(record.amount, record.currency)}</Typography.Text>
        ),
      },
      {
        title: t('expenses.field.reason'),
        dataIndex: 'reason',
        key: 'reason',
        ellipsis: true,
      },
      {
        title: t('expenses.field.status'),
        dataIndex: 'status',
        key: 'status',
        width: 110,
        render: (_, record) => <StatusTag status={record.status} />,
      },
      {
        title: t('expenses.field.submitted'),
        dataIndex: 'submittedAtUtc',
        key: 'submittedAtUtc',
        width: 180,
        render: (_, record) => formatDateTime(record.submittedAtUtc ?? record.updatedAtUtc),
      },
      {
        title: t('expenses.field.actions'),
        key: 'actions',
        width: 280,
        fixed: 'right',
        render: (_, record) => (
          <Space size="small">
            <Link to={`/expenses/${record.id}`}>
              <Button type="link" size="small" icon={<EyeOutlined />}>
                {t('expenses.action.view')}
              </Button>
            </Link>
            {canApprove && (
              <Popconfirm
                title={t('expenses.confirm.approve')}
                description={t('expenses.summary.amount', { amount: formatCurrency(record.amount, record.currency) })}
                onConfirm={() => approveExpense(record)}
                okText={t('expenses.action.approveShort')}
                cancelText={t('expenses.action.cancel')}
              >
                <Button
                  type="link"
                  size="small"
                  icon={<CheckOutlined />}
                  loading={approvePendingId === record.id}
                >
                  {t('expenses.action.approveShort')}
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
                {t('expenses.action.reject')}
              </Button>
            )}
          </Space>
        ),
      },
    ],
    [approveExpense, approvePendingId, canApprove, canReject, t],
  );

  const { columns: resizableColumns, components: tableComponents } = useResizableColumns(columns, {
    tableKey: 'expenses.pending',
  });

  return (
    <PageContainer
      title={<h1>{t('expenses.pending.title')}</h1>}
      content={t('expenses.pending.hint')}
      extra={
        <Button icon={<ReloadOutlined />} onClick={() => void refetch()} loading={isFetching}>
          {t('expenses.pending.refresh')}
        </Button>
      }
    >
      <div className="page-stack">
        <ProTable<ExpenseRequestDto>
          headerTitle={t('expenses.pending.records')}
          search={false}
          options={{
            reload: () => void refetch(),
            density: true,
            setting: true,
          }}
          rowKey="id"
          columns={resizableColumns}
          components={tableComponents}
          dataSource={data?.items ?? []}
          loading={isLoading || isFetching}
          scroll={{ x: 1100 }}
          locale={{
            emptyText: <Empty description={t('expenses.pending.empty')} />,
          }}
          pagination={{
            current: data?.page ?? page,
            pageSize: data?.pageSize ?? pageSize,
            total: data?.total ?? 0,
            showSizeChanger: true,
            pageSizeOptions: ['10', '20', '50', '100'],
            showTotal: (total) => t('expenses.pending.total', { total }),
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
