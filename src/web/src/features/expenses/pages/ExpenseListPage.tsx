import { ProTable, type ProColumns } from '@ant-design/pro-components/table';
import type { ProFormInstance } from '@ant-design/pro-components/form';
import { PageContainer } from '@ant-design/pro-components/layout';
import React, { useEffect, useMemo, useRef, useState } from 'react';
import {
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
import { keepPreviousData, useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { Link, useNavigate, useSearchParams } from 'react-router-dom';
import { ApiError } from '@/api/client';
import { expenseApi } from '../api';
import type { ExpenseRequestDto, ExpenseStatus } from '../types';
import { useAuth } from '@/app/providers/AuthContext';
import { EXPENSE_STATUS_KEYS } from '../constants/status';
import { useI18n } from '@/shared/i18n';
import { formatCurrency, formatDateTime } from '@/shared/utils/format';
import { BUTTON_CODES } from '../constants/buttonCodes';
import { expensesKeys } from '../api/queryKeys';
import { dashboardKeys } from '../api/dashboard';
import { jobsKeys } from '@/features/jobs/api/queryKeys';
import { StatusTag } from '../components/StatusTag';
import { PermissionGuard } from '@/shared/guards/PermissionGuard';
import { useResizableColumns } from '@/shared/hooks/useResizableColumns';
import { ExpenseFormModal } from '../components/ExpenseFormModal';
import { ExpenseImportModal } from '../components/ExpenseImportModal';

const VALID_STATUSES = new Set(Object.keys(EXPENSE_STATUS_KEYS));

interface ExpenseSearchFormValues {
  scope?: 'all' | 'mine';
  status?: ExpenseStatus;
  keyword?: string;
}

export const ExpenseListPage: React.FC = () => {
  const { t } = useI18n();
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

  const { data, isLoading, refetch, isFetching } = useQuery({
    queryKey: expensesKeys.list(queryParams),
    queryFn: ({ signal }) => expenseApi.list(queryParams, signal),
    placeholderData: keepPreviousData,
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
      message.success(t('expenses.list.exportQueued', { id: res.jobId.slice(0, 8) }));
      await qc.invalidateQueries({ queryKey: jobsKeys.all });
      navigate('/jobs');
    },
  });

  const deleteMutation = useMutation({
    mutationFn: (record: ExpenseRequestDto) => expenseApi.delete(record.id, record.rowVersion),
    onSuccess: async () => {
      message.success(t('expenses.message.deleted'));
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

  const deleteExpense = deleteMutation.mutate;
  const deletePendingId = deleteMutation.isPending ? deleteMutation.variables?.id : undefined;

  const handleTableChange = (pagination: TablePaginationConfig) => {
    updateParams({
      page: String(pagination.current ?? 1),
      pageSize: String(pagination.pageSize ?? 20),
    });
  };

  const columns = useMemo<ProColumns<ExpenseRequestDto>[]>(
    () => [
      {
        title: t('expenses.list.scope'),
        dataIndex: 'scope',
        key: 'scope',
        hideInTable: true,
        valueType: 'select',
        fieldProps: {
          allowClear: false,
          options: [
            { label: t('expenses.list.all'), value: 'all' },
            { label: t('expenses.list.mine'), value: 'mine' },
          ],
        },
      },
      {
        title: t('expenses.list.keyword'),
        dataIndex: 'keyword',
        key: 'keyword',
        hideInTable: true,
        fieldProps: {
          allowClear: true,
          placeholder: t('expenses.list.keywordHint'),
        },
      },
      { title: t('expenses.field.applicant'), dataIndex: 'applicantName', key: 'applicantName', width: 130, search: false },
      {
        title: t('expenses.field.department'),
        dataIndex: 'departmentNameSnapshot',
        key: 'departmentNameSnapshot',
        width: 140,
        search: false,
      },
      {
        title: t('expenses.field.amount'),
        dataIndex: 'amount',
        key: 'amount',
        width: 150,
        align: 'right',
        search: false,
        render: (_, record) => (
          <Typography.Text strong>{formatCurrency(record.amount, record.currency)}</Typography.Text>
        ),
      },
      { title: t('expenses.field.reason'), dataIndex: 'reason', key: 'reason', ellipsis: true, search: false },
      {
        title: t('expenses.field.status'),
        dataIndex: 'status',
        key: 'status',
        width: 120,
        valueType: 'select',
        fieldProps: {
          allowClear: true,
          placeholder: t('expenses.list.statusHint'),
          options: Object.entries(EXPENSE_STATUS_KEYS).map(([value, key]) => ({ value, label: t(key) })),
        },
        render: (_, record) => <StatusTag status={record.status} />,
      },
      {
        title: t('expenses.field.created'),
        dataIndex: 'createdAtUtc',
        key: 'createdAtUtc',
        width: 180,
        search: false,
        render: (_, record) => formatDateTime(record.createdAtUtc),
      },
      {
        title: t('expenses.field.actions'),
        key: 'actions',
        width: 270,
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
                  {t('expenses.action.details')}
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
                  {t('expenses.action.edit')}
                </Button>
              )}
              {canDelete && (
                <Popconfirm
                  title={t('expenses.confirm.delete')}
                  description={t('expenses.list.deleteHint')}
                  okText={t('expenses.confirm.deleteButton')}
                  cancelText={t('expenses.action.cancel')}
                  onConfirm={() => deleteExpense(record)}
                >
                  <Button
                    type="link"
                    size="small"
                    danger
                    icon={<DeleteOutlined />}
                    loading={deletePendingId === record.id}
                  >
                    {t('expenses.action.delete')}
                  </Button>
                </Popconfirm>
              )}
            </Space>
          );
        },
      },
    ],
    [canDeleteDraft, canEditDraft, deleteExpense, deletePendingId, t, user?.id],
  );

  const { columns: resizableColumns, components: tableComponents } = useResizableColumns(columns, {
    tableKey: 'expenses.list',
  });

  return (
    <PageContainer
      title={<h1>{t('expenses.list.title')}</h1>}
      extra={
        <Space wrap>
          <Button icon={<ReloadOutlined />} onClick={() => void refetch()} loading={isFetching}>
            {t('expenses.action.refresh')}
          </Button>
          <PermissionGuard permission="expenses.export" button={BUTTON_CODES.EXPENSES_EXPORT}>
            <Button
              icon={<DownloadOutlined />}
              loading={exportMutation.isPending}
              onClick={() => exportMutation.mutate()}
            >
              {t('expenses.list.export')}
            </Button>
          </PermissionGuard>
          <PermissionGuard permission="expenses.create" button={BUTTON_CODES.EXPENSES_CREATE}>
            <Button icon={<UploadOutlined />} onClick={() => setImportModalOpen(true)}>
              {t('expenses.list.import')}
            </Button>
            <Button
              type="primary"
              icon={<PlusOutlined />}
              onClick={() => {
                setEditingExpense(null);
                setModalOpen(true);
              }}
            >
              {t('expenses.list.create')}
            </Button>
          </PermissionGuard>
        </Space>
      }
    >
      <div className="page-stack">
        <ProTable<ExpenseRequestDto, ExpenseSearchFormValues>
          headerTitle={t('expenses.list.records')}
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
          columns={resizableColumns}
          components={tableComponents}
          dataSource={data?.items ?? []}
          loading={isLoading || isFetching}
          scroll={{ x: 1080 }}
          locale={{
            emptyText: <Empty description={t('expenses.list.empty')} />,
          }}
          pagination={{
            current: data?.page ?? page,
            pageSize: data?.pageSize ?? pageSize,
            total: data?.total ?? 0,
            showSizeChanger: true,
            pageSizeOptions: ['10', '20', '50', '100'],
            showTotal: (total) => t('expenses.list.total', { total }),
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
