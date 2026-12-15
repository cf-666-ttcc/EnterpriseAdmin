import { ModalForm, ProFormTextArea } from '@ant-design/pro-components/form';
import { ProTable, type ProColumns } from '@ant-design/pro-components/table';
import { PageContainer } from '@ant-design/pro-components/layout';
import React, { useMemo, useState } from 'react';
import {
  Alert,
  App as AntdApp,
  Button,
  Empty,
  Input,
  Popconfirm,
  Segmented,
  Select,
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
import type { CurrencyCode } from '@/api/types';
import type { ExpenseImportRowInput, ExpenseRequestDto, ExpenseStatus } from './types';
import { useAuth } from '@/app/AuthContext';
import { EXPENSE_STATUS_OPTIONS } from './status';
import {
  formatCurrency,
  formatDateTime,
  isValidDecimalAmount,
} from '@/shared/format';
import { BUTTON_CODES } from './buttonCodes';
import { expensesKeys } from './queryKeys';
import { dashboardKeys } from '@/features/dashboard/queryKeys';
import { jobsKeys } from '@/features/jobs/queryKeys';
import { StatusTag } from './StatusTag';
import { PermissionGuard } from '@/shared/PermissionGuard';
import { ExpenseFormModal } from './ExpenseFormModal';

const VALID_STATUSES = new Set<string>(EXPENSE_STATUS_OPTIONS.map((o) => o.value));
const VALID_CURRENCIES = new Set<CurrencyCode>(['CNY', 'USD', 'EUR']);
const DEFAULT_IMPORT_SAMPLE = 'CNY,120.00,差旅交通费\nCNY,350.50,客户接待餐费';

export const ExpenseListPage: React.FC = () => {
  const [searchParams, setSearchParams] = useSearchParams();
  const { user, hasPermission, hasButton } = useAuth();
  const { message } = AntdApp.useApp();
  const navigate = useNavigate();
  const qc = useQueryClient();

  const canEditDraft = hasPermission('expenses.create') && hasButton(BUTTON_CODES.EXPENSES_EDIT);
  const canDeleteDraft = hasPermission('expenses.create') && hasButton(BUTTON_CODES.EXPENSES_DELETE);
  const [modalOpen, setModalOpen] = useState(false);
  const [editingExpense, setEditingExpense] = useState<ExpenseRequestDto | null>(null);
  const [importModalOpen, setImportModalOpen] = useState(false);
  // Stable batchKey per modal open so retries/double-clicks reuse backend idempotency deduplication
  const [importBatchKey, setImportBatchKey] = useState(() => `web-${Date.now()}`);

  const page = Math.max(1, Number(searchParams.get('page')) || 1);
  const pageSize = Math.min(100, Math.max(1, Number(searchParams.get('pageSize')) || 20));
  const rawStatus = searchParams.get('status') ?? undefined;
  const status = rawStatus && VALID_STATUSES.has(rawStatus) ? (rawStatus as ExpenseStatus) : undefined;
  const mineOnly = searchParams.get('mineOnly') === 'true';
  const keyword = searchParams.get('keyword') ?? '';
  const [prevKeyword, setPrevKeyword] = useState(keyword);
  const [keywordInput, setKeywordInput] = useState(keyword);

  // Keep search input in sync when URL query changes via back/forward or dashboard navigation
  if (keyword !== prevKeyword) {
    setPrevKeyword(keyword);
    setKeywordInput(keyword);
  }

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

  const importMutation = useMutation({
    mutationFn: ({ batchKey, rows }: { batchKey: string; rows: ExpenseImportRowInput[] }) =>
      expenseApi.importDrafts({ batchKey, rows }),
    onSuccess: async (res) => {
      message.success(`草稿导入任务已入队（任务编号：${res.jobId.slice(0, 8)}）`);
      setImportModalOpen(false);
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

  const openImportModal = () => {
    setImportBatchKey(`web-${Date.now()}-${Math.random().toString(36).slice(2, 8)}`);
    setImportModalOpen(true);
  };

  const handleImportConfirm = async ({ csv }: { csv: string }) => {
    const lines = csv
      .split(/\r?\n/)
      .map((l) => l.trim())
      .filter(Boolean);
    const rows: ExpenseImportRowInput[] = [];
    for (let i = 0; i < lines.length; i++) {
      const parts = (lines[i] ?? '').split(',').map((p) => p.trim());
      const currency = (parts[0] ?? 'CNY').toUpperCase() as CurrencyCode;
      const amount = parts[1] ?? '';
      const reason = parts.slice(2).join(',');
      if (!VALID_CURRENCIES.has(currency) || !isValidDecimalAmount(amount) || reason.length < 2) {
        message.error(`第 ${i + 1} 行格式无效，请按「币种,金额,事由」格式填写`);
        return;
      }
      rows.push({ rowNumber: i + 1, currency, amount, reason });
    }
    importMutation.mutate({ batchKey: importBatchKey, rows });
  };

  const handleTableChange = (pagination: TablePaginationConfig) => {
    updateParams({
      page: String(pagination.current ?? 1),
      pageSize: String(pagination.pageSize ?? 20),
    });
  };

  const columns = useMemo<ProColumns<ExpenseRequestDto>[]>(
    () => [
      { title: '申请人', dataIndex: 'applicantName', key: 'applicantName', width: 130 },
      { title: '提交部门', dataIndex: 'departmentNameSnapshot', key: 'departmentNameSnapshot', width: 140 },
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
      { title: '申请事由', dataIndex: 'reason', key: 'reason', ellipsis: true },
      {
        title: '状态',
        dataIndex: 'status',
        key: 'status',
        width: 120,
        render: (_, record) => <StatusTag status={record.status} />,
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
        width: 210,
        fixed: 'right',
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
            <Button icon={<UploadOutlined />} onClick={openImportModal}>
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
        <div className="filter-bar">
          <Space wrap>
            <Segmented
              value={mineOnly ? 'mine' : 'all'}
              onChange={(val) =>
                updateParams({
                  mineOnly: val === 'mine' ? 'true' : undefined,
                  page: '1',
                })
              }
              options={[
                { label: '全部可见申请', value: 'all' },
                { label: '我的申请', value: 'mine' },
              ]}
            />
            <Select
              allowClear
              placeholder="按状态筛选"
              style={{ width: 150 }}
              value={status}
              options={EXPENSE_STATUS_OPTIONS}
              onChange={(val) => updateParams({ status: val, page: '1' })}
            />
            <Input.Search
              allowClear
              placeholder="搜索事由关键字"
              style={{ width: 240 }}
              value={keywordInput}
              onChange={(e) => setKeywordInput(e.target.value)}
              onSearch={(val) => updateParams({ keyword: val.trim() || undefined, page: '1' })}
            />
          </Space>
        </div>

        {isError && (
          <Alert
            type="error"
            showIcon
            title="费用申请列表加载失败"
            description={error instanceof Error ? error.message : '请稍后重试'}
            action={
              <Button size="small" onClick={() => void refetch()}>
                重试
              </Button>
            }
          />
        )}

        <ProTable<ExpenseRequestDto>
          headerTitle="申请记录"
          search={false}
          options={{ reload: false }}
          rowKey="id"
          columns={columns}
          dataSource={data?.items ?? []}
          loading={isLoading}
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

        <ModalForm<{ csv: string }>
          title="批量导入费用草稿"
          open={importModalOpen}
          width={600}
          initialValues={{ csv: DEFAULT_IMPORT_SAMPLE }}
          modalProps={{
            okText: '确认入队导入',
            onCancel: () => setImportModalOpen(false),
            destroyOnHidden: true,
          }}
          submitter={{ submitButtonProps: { loading: importMutation.isPending } }}
          onFinish={handleImportConfirm}
        >
          <Alert
            type="info"
            showIcon
            style={{ marginBottom: 12 }}
            title="仅导入本人的费用草稿，系统按批次与行号去重。"
          />
          <ProFormTextArea
            name="csv"
            label="导入内容"
            extra="每行一条记录，依次填写币种（CNY / USD / EUR）、金额、事由，用英文逗号分隔。"
            rules={[{ required: true, whitespace: true, message: '请输入至少一行导入数据' }]}
            fieldProps={{ autoSize: { minRows: 6, maxRows: 12 } }}
          />
        </ModalForm>
      </div>
    </PageContainer>
  );
};
