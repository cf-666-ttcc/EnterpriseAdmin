import { ProTable, type ProColumns } from '@ant-design/pro-components/table';
import type { ProFormInstance } from '@ant-design/pro-components/form';
import { PageContainer } from '@ant-design/pro-components/layout';
import React, { useEffect, useMemo, useRef, useState } from 'react';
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
import {
  DeleteOutlined,
  DownloadOutlined,
  EditOutlined,
  EyeOutlined,
  PlusOutlined,
  ReloadOutlined,
  UploadOutlined,
} from '@ant-design/icons';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { Link, useNavigate, useSearchParams } from 'react-router-dom';
import { ApiError } from '@/api/client';
import { expenseApi } from './api';
import type { ExpenseRequestDto, ExpenseStatus } from './types';
import { useAuth } from '@/app/AuthContext';
import { EXPENSE_STATUS_OPTIONS } from './status';
import { formatCurrency, formatDateTime } from '@/shared/format';
import { formatApiErrorDescription } from '@/shared/formErrors';
import { BUTTON_CODES } from './buttonCodes';
import { expensesKeys } from './queryKeys';
import { dashboardKeys } from '@/features/dashboard/queryKeys';
import { jobsKeys } from '@/features/jobs/queryKeys';
import { StatusTag } from './StatusTag';
import { PermissionGuard } from '@/shared/PermissionGuard';
import { ExpenseFormModal } from './ExpenseFormModal';
import { ExpenseImportModal } from './ExpenseImportModal';

const VALID_STATUSES = new Set<string>(EXPENSE_STATUS_OPTIONS.map((o) => o.value));

interface ExpenseSearchFormValues {
  scope?: 'all' | 'mine';
  status?: ExpenseStatus;
  keyword?: string;
}

export const ExpenseListPage: React.FC = () => {
  const [searchParams, setSearchParams] = useSearchParams();
  const { user, hasPermission, hasButton } = useAuth();
  const { message } = AntdApp.useApp();
  const navigate = useNavigate();
  const qc = useQueryClient();
  const formRef = useRef<ProFormInstance<ExpenseSearchFormValues> | undefined>(undefined);

  const canEditDraft = hasPermission('expenses.create') && hasButton(BUTTON_CODES.EXPENSES_EDIT);
  const canDeleteDraft = hasPermission('expenses.create') && hasButton(BUTTON_CODES.EXPENSES_DELETE);
  const [modalOpen, setModalOpen] = useState(false);
  const [editingExpense, setEditingExpense] = useState<ExpenseRequestDto | null>(null);
  const [importModalOpen, setImportModalOpen] = useState(false);

  // URL search params are the single source of truth for applied filters & CSV export
  const page = Math.max(1, Number(searchParams.get('page')) || 1);
  const pageSize = Math.min(100, Math.max(1, Number(searchParams.get('pageSize')) || 20));
  const rawStatus = searchParams.get('status') ?? undefined;
  const status = rawStatus && VALID_STATUSES.has(rawStatus) ? (rawStatus as ExpenseStatus) : undefined;
  const mineOnly = searchParams.get('mineOnly') === 'true';
  const keyword = searchParams.get('keyword') ?? '';

  // Keep ProTable search form synced when URL changes (refresh, deep link, dashboard shortcut, back/forward)
  useEffect(() => {
    formRef.current?.setFieldsValue({
      scope: mineOnly ? 'mine' : 'all',
      status,
      keyword: keyword || undefined,
    });
  }, [keyword, mineOnly, status]);

  const updateParams = (patch: Record<string, string | undefined>) => {
    const next = new URLSearchParams(searchParams);
    for (const [k, v] of Object.entries(patch)) {
      if (v === undefined || v === '') {
        next.delete(k);
      } else {
        next.set(k, v);
      }
    }
    setSearchParams(next, { replace: true });
  };

  const queryParams = useMemo(
    () => ({
      page,
      pageSize,
      status,
      mineOnly,
      keyword: keyword || undefined,
      sortBy: 'createdAt' as const,
      sortDir: 'desc' as const,
    }),
    [page, pageSize, status, mineOnly, keyword],
  );

  const { data, isLoading, isError, error, refetch, isFetching } = useQuery({
    queryKey: expensesKeys.list(queryParams),
    queryFn: ({ signal }) => expenseApi.list(queryParams, signal),
  });

  // Always exports using URL applied conditions, never unsubmitted draft form values
  const exportMutation = useMutation({
    mutationFn: () =>
      expenseApi.exportCsv({
        status,
        mineOnly,
        keyword: keyword || undefined,
      }),
    onSuccess: async (res) => {
      message.success(`导出任务已入队（任务编号：${res.jobId.slice(0, 8)}），正在前往任务中心`);
      await qc.invalidateQueries({ queryKey: jobsKeys.all });
      navigate('/jobs');
    },
  });

  const deleteMutation = useMutation({
    mutationFn: (record: ExpenseRequestDto) => expenseApi.delete(record.id, record.rowVersion),
    onSuccess: async () => {
      message.success('草稿已删除');
      await Promise.all([
        qc.invalidateQueries({ queryKey: expensesKeys.all }),
        qc.invalidateQueries({ queryKey: dashboardKeys.all }),
      ]);
    },
    onError: (err) => {
      if (err instanceof ApiError && err.status === 409) {
        void qc.invalidateQueries({ queryKey: expensesKeys.all });
      }
    },
  });

  const handleTableChange = (pagination: TablePaginationConfig) => {
    updateParams({
      page: String(pagination.current ?? 1),
      pageSize: String(pagination.pageSize ?? 20),
    });
  };

  const columns = useMemo<ProColumns<ExpenseRequestDto>[]>(
    () => [
      {
        title: '申请范围',
        dataIndex: 'scope',
        key: 'scope',
        hideInTable: true,
        valueType: 'select',
        fieldProps: {
          allowClear: false,
          options: [
            { label: '全部可见申请', value: 'all' },
            { label: '我的申请', value: 'mine' },
          ],
        },
      },
      {
        title: '关键字',
        dataIndex: 'keyword',
        key: 'keyword',
        hideInTable: true,
        fieldProps: {
          allowClear: true,
          placeholder: '搜索事由关键字',
        },
      },
      { title: '申请人', dataIndex: 'applicantName', key: 'applicantName', width: 130, search: false },
      {
        title: '提交部门',
        dataIndex: 'departmentNameSnapshot',
        key: 'departmentNameSnapshot',
        width: 140,
        search: false,
      },
      {
        title: '申请金额',
        dataIndex: 'amount',
        key: 'amount',
        width: 150,
        align: 'right',
        search: false,
        render: (_, record) => (
          <Typography.Text strong>{formatCurrency(record.amount, record.currency)}</Typography.Text>
        ),
      },
      { title: '申请事由', dataIndex: 'reason', key: 'reason', ellipsis: true, search: false },
      {
        title: '状态',
        dataIndex: 'status',
        key: 'status',
        width: 120,
        valueType: 'select',
        fieldProps: {
          allowClear: true,
          placeholder: '按状态筛选',
          options: EXPENSE_STATUS_OPTIONS,
        },
        render: (_, record) => <StatusTag status={record.status} />,
      },
      {
        title: '创建时间',
        dataIndex: 'createdAtUtc',
        key: 'createdAtUtc',
        width: 180,
        search: false,
        render: (_, record) => formatDateTime(record.createdAtUtc),
      },
      {
        title: '操作',
        key: 'actions',
        width: 210,
        fixed: 'right',
        search: false,
        render: (_, record) => {
          const isOwnDraft = record.status === 'Draft' && record.applicantId === user?.id;
          const canEdit = canEditDraft && isOwnDraft;
          const canDelete = canDeleteDraft && isOwnDraft;
          return (
            <Space size="small">
              <Link to={`/expenses/${record.id}`}>
                <Button type="link" size="small" icon={<EyeOutlined />}>
                  详情
                </Button>
              </Link>
              {canEdit && (
                <Button
                  type="link"
                  size="small"
                  icon={<EditOutlined />}
                  onClick={() => {
                    setEditingExpense(record);
                    setModalOpen(true);
                  }}
                >
                  编辑
                </Button>
              )}
              {canDelete && (
                <Popconfirm
                  title="确认删除该草稿？"
                  description="删除后将从列表中移除。"
                  okText="确认删除"
                  cancelText="取消"
                  onConfirm={() => deleteMutation.mutate(record)}
                >
                  <Button
                    type="link"
                    size="small"
                    danger
                    icon={<DeleteOutlined />}
                    loading={deleteMutation.isPending && deleteMutation.variables?.id === record.id}
                  >
                    删除
                  </Button>
                </Popconfirm>
              )}
            </Space>
          );
        },
      },
    ],
    [canDeleteDraft, canEditDraft, deleteMutation, user?.id],
  );

  return (
    <PageContainer
      title={<h1>费用申请管理</h1>}
      extra={
        <Space wrap>
          <Button icon={<ReloadOutlined />} onClick={() => void refetch()} loading={isFetching}>
            刷新
          </Button>
          <PermissionGuard permission="expenses.export" button={BUTTON_CODES.EXPENSES_EXPORT}>
            <Button
              icon={<DownloadOutlined />}
              loading={exportMutation.isPending}
              onClick={() => exportMutation.mutate()}
            >
              导出 CSV
            </Button>
          </PermissionGuard>
          <PermissionGuard permission="expenses.create" button={BUTTON_CODES.EXPENSES_CREATE}>
            <Button icon={<UploadOutlined />} onClick={() => setImportModalOpen(true)}>
              导入草稿
            </Button>
            <Button
              type="primary"
              icon={<PlusOutlined />}
              onClick={() => {
                setEditingExpense(null);
                setModalOpen(true);
              }}
            >
              新建申请
            </Button>
          </PermissionGuard>
        </Space>
      }
    >
      <div className="page-stack">
        {isError && (
          <Alert
            type="error"
            showIcon
            title="费用申请列表加载失败"
            description={formatApiErrorDescription(error)}
            action={
              <Button size="small" onClick={() => void refetch()}>
                重试
              </Button>
            }
          />
        )}

        <ProTable<ExpenseRequestDto, ExpenseSearchFormValues>
          headerTitle="申请记录"
          formRef={formRef}
          form={{
            initialValues: {
              scope: 'all',
              status: undefined,
              keyword: undefined,
            },
          }}
          search={{
            labelWidth: 'auto',
            defaultCollapsed: false,
          }}
          options={{
            reload: () => void refetch(),
            density: true,
            setting: true,
          }}
          onSubmit={(values) => {
            const nextStatus =
              typeof values.status === 'string' && VALID_STATUSES.has(values.status)
                ? values.status
                : undefined;
            const nextKeyword = typeof values.keyword === 'string' ? values.keyword.trim() : '';
            updateParams({
              mineOnly: values.scope === 'mine' ? 'true' : undefined,
              status: nextStatus,
              keyword: nextKeyword || undefined,
              page: '1',
            });
          }}
          onReset={() => {
            updateParams({
              mineOnly: undefined,
              status: undefined,
              keyword: undefined,
              page: '1',
            });
          }}
          rowKey="id"
          columns={columns}
          dataSource={data?.items ?? []}
          loading={isLoading || isFetching}
          scroll={{ x: 1080 }}
          locale={{
            emptyText: <Empty description="暂无符合条件的费用申请" />,
          }}
          pagination={{
            current: data?.page ?? page,
            pageSize: data?.pageSize ?? pageSize,
            total: data?.total ?? 0,
            showSizeChanger: true,
            pageSizeOptions: ['10', '20', '50', '100'],
            showTotal: (total) => `共 ${total} 条记录`,
          }}
          onChange={handleTableChange}
        />

        <ExpenseFormModal
          open={modalOpen}
          editingExpense={editingExpense}
          onClose={() => {
            setModalOpen(false);
            setEditingExpense(null);
          }}
        />

        <ExpenseImportModal open={importModalOpen} onClose={() => setImportModalOpen(false)} />
      </div>
    </PageContainer>
  );
};
