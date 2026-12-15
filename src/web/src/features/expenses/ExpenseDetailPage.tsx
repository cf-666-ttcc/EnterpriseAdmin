import { PageContainer } from '@ant-design/pro-components/layout';
import { ProDescriptions } from '@ant-design/pro-components/descriptions';
import React, { useState } from 'react';
import {
  Alert,
  App as AntdApp,
  Button,
  Card,
  Empty,
  Popconfirm,
  Skeleton,
  Space,
  Timeline,
  Typography,
} from 'antd';
import {
  ArrowLeftOutlined,
  CheckOutlined,
  CloseOutlined,
  CopyOutlined,
  DeleteOutlined,
  EditOutlined,
  ReloadOutlined,
  RollbackOutlined,
  SendOutlined,
} from '@ant-design/icons';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useNavigate, useParams } from 'react-router-dom';
import { expenseApi } from './api';
import { ApiError } from '@/api/client';
import { useAuth } from '@/app/AuthContext';
import { BUTTON_CODES } from './buttonCodes';
import { formatCurrency, formatDateTime } from '@/shared/format';
import { formatApiErrorDescription } from '@/shared/formErrors';
import { expensesKeys } from './queryKeys';
import { dashboardKeys } from '@/features/dashboard/queryKeys';
import { RejectExpenseModal } from './RejectExpenseModal';
import { StatusTag } from './StatusTag';
import { ExpenseFormModal } from './ExpenseFormModal';

const ACTION_LABELS: Record<string, string> = {
  Created: '创建草稿',
  Updated: '编辑草稿',
  Submitted: '提交审批',
  Approved: '审批通过',
  Rejected: '审批驳回',
  Withdrawn: '申请人撤回',
  Deleted: '删除草稿',
};

const ACTION_COLORS: Record<string, string> = {
  Created: 'gray',
  Updated: 'blue',
  Submitted: 'blue',
  Approved: 'green',
  Rejected: 'red',
  Withdrawn: 'orange',
  Deleted: 'red',
};

export const ExpenseDetailPage: React.FC = () => {
  const { id } = useParams<{ id: string }>();
  const navigate = useNavigate();
  const { user, hasPermission, hasButton } = useAuth();
  const { message } = AntdApp.useApp();
  const qc = useQueryClient();

  // Single modal controller eliminates dual mounted ExpenseFormModal instances
  const [formMode, setFormMode] = useState<'edit' | 'copy' | null>(null);
  const [rejectModalOpen, setRejectModalOpen] = useState(false);

  const detailQuery = useQuery({
    queryKey: expensesKeys.detail(id ?? ''),
    queryFn: ({ signal }) => expenseApi.getById(id!, signal),
    enabled: Boolean(id),
  });

  // Fetch timeline in parallel with detail (eliminates sequential waterfall)
  const timelineQuery = useQuery({
    queryKey: expensesKeys.timeline(id ?? ''),
    queryFn: ({ signal }) => expenseApi.getTimeline(id!, signal),
    enabled: Boolean(id),
  });

  const refreshDetailOnly = async () => {
    await Promise.all([detailQuery.refetch(), timelineQuery.refetch()]);
  };

  const invalidateAll = async () => {
    await Promise.all([
      qc.invalidateQueries({ queryKey: expensesKeys.all }),
      qc.invalidateQueries({ queryKey: dashboardKeys.all }),
    ]);
  };

  const submitMutation = useMutation({
    mutationFn: (rowVersion: string) => expenseApi.submit(id!, { rowVersion }),
    onSuccess: async () => {
      message.success('费用申请已提交审批');
      await invalidateAll();
    },
    onError: (err) => {
      if (err instanceof ApiError && err.status === 409) {
        void invalidateAll();
      }
    },
  });

  const withdrawMutation = useMutation({
    mutationFn: (rowVersion: string) => expenseApi.withdraw(id!, { rowVersion }),
    onSuccess: async () => {
      message.success('费用申请已撤回');
      await invalidateAll();
    },
    onError: (err) => {
      if (err instanceof ApiError && err.status === 409) {
        void invalidateAll();
      }
    },
  });

  const approveMutation = useMutation({
    mutationFn: (rowVersion: string) => expenseApi.approve(id!, { rowVersion }),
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
    mutationFn: ({ rowVersion, reason }: { rowVersion: string; reason: string }) =>
      expenseApi.reject(id!, { rowVersion, reason }),
    onSuccess: async () => {
      message.success('已驳回该费用申请');
      setRejectModalOpen(false);
      await invalidateAll();
    },
    onError: (err) => {
      if (err instanceof ApiError && err.status === 409) {
        setRejectModalOpen(false);
        void invalidateAll();
      }
    },
  });

  const deleteMutation = useMutation({
    mutationFn: (rowVersion: string) => expenseApi.delete(id!, rowVersion),
    onSuccess: async () => {
      message.success('草稿已删除');
      await invalidateAll();
      navigate('/expenses', { replace: true });
    },
    onError: (err) => {
      if (err instanceof ApiError && err.status === 409) {
        void invalidateAll();
      }
    },
  });

  if (detailQuery.isLoading) {
    return (
      <PageContainer title={<h1>费用申请详情</h1>}>
        <Card>
          <Skeleton active paragraph={{ rows: 6 }} />
        </Card>
      </PageContainer>
    );
  }

  if (detailQuery.isError) {
    const err = detailQuery.error;
    const isNotFound = err instanceof ApiError && err.status === 404;
    return (
      <PageContainer
        title={<h1>费用申请详情</h1>}
        extra={
          <Button icon={<ArrowLeftOutlined />} onClick={() => navigate('/expenses')}>
            返回列表
          </Button>
        }
      >
        <Alert
          type={isNotFound ? 'warning' : 'error'}
          showIcon
          title={isNotFound ? '申请不存在或您无权查看' : '加载费用申请详情失败'}
          description={formatApiErrorDescription(err)}
          action={
            !isNotFound ? (
              <Button size="small" onClick={() => void detailQuery.refetch()}>
                重试
              </Button>
            ) : undefined
          }
        />
      </PageContainer>
    );
  }

  const expense = detailQuery.data;
  if (!expense) {
    return (
      <PageContainer title={<h1>费用申请详情</h1>}>
        <Card>
          <Empty description="未找到费用申请" />
        </Card>
      </PageContainer>
    );
  }

  const isApplicant = expense.applicantId === user?.id;
  const isTerminal =
    expense.status === 'Approved' ||
    expense.status === 'Rejected' ||
    expense.status === 'Withdrawn';

  const canEdit =
    expense.status === 'Draft' &&
    isApplicant &&
    hasPermission('expenses.create') &&
    hasButton(BUTTON_CODES.EXPENSES_EDIT);
  const canDelete =
    expense.status === 'Draft' &&
    isApplicant &&
    hasPermission('expenses.create') &&
    hasButton(BUTTON_CODES.EXPENSES_DELETE);
  const canSubmit =
    expense.status === 'Draft' &&
    isApplicant &&
    hasPermission('expenses.create') &&
    hasButton(BUTTON_CODES.EXPENSES_SUBMIT);
  const canWithdraw =
    expense.status === 'PendingApproval' &&
    isApplicant &&
    hasPermission('expenses.create') &&
    hasButton(BUTTON_CODES.EXPENSES_WITHDRAW);
  const canApprove =
    expense.status === 'PendingApproval' &&
    !isApplicant &&
    hasPermission('expenses.approve') &&
    hasButton(BUTTON_CODES.EXPENSES_APPROVE);
  const canReject =
    expense.status === 'PendingApproval' &&
    !isApplicant &&
    hasPermission('expenses.approve') &&
    hasButton(BUTTON_CODES.EXPENSES_REJECT);
  const canCopyAsDraft =
    isTerminal &&
    isApplicant &&
    hasPermission('expenses.create') &&
    hasButton(BUTTON_CODES.EXPENSES_COPY);

  const availableActionSummary = [
    canEdit && '编辑草稿',
    canSubmit && '提交审批',
    canDelete && '删除草稿',
    canWithdraw && '撤回申请',
    canApprove && '审批通过',
    canReject && '驳回',
    canCopyAsDraft && '复制为新草稿',
  ].filter(Boolean) as string[];

  return (
    <PageContainer
      title={<h1>费用申请详情</h1>}
      subTitle={`单据编号 ${expense.id.slice(0, 8)}`}
      tags={<StatusTag status={expense.status} />}
      content={
        <Space size="middle" wrap>
          <span>申请人：{expense.applicantName}</span>
          <span>部门：{expense.departmentNameSnapshot}</span>
          <span>金额：{formatCurrency(expense.amount, expense.currency)}</span>
          <Typography.Text type="secondary">
            当前可执行：{availableActionSummary.length > 0 ? availableActionSummary.join(' / ') : '仅查看'}
          </Typography.Text>
        </Space>
      }
      extra={
        <Space wrap>
          <Button icon={<ArrowLeftOutlined />} onClick={() => navigate('/expenses')}>
            返回列表
          </Button>
          <Button
            icon={<ReloadOutlined />}
            onClick={() => void refreshDetailOnly()}
            loading={detailQuery.isFetching || timelineQuery.isFetching}
          >
            刷新状态
          </Button>

          {canEdit && (
            <Button icon={<EditOutlined />} onClick={() => setFormMode('edit')}>
              编辑草稿
            </Button>
          )}

          {canDelete && (
            <Popconfirm
              title="确认删除该草稿？"
              description="删除后将无法继续编辑或提交。"
              onConfirm={() => deleteMutation.mutate(expense.rowVersion)}
              okText="确认删除"
              cancelText="取消"
            >
              <Button
                danger
                icon={<DeleteOutlined />}
                loading={deleteMutation.isPending}
              >
                删除草稿
              </Button>
            </Popconfirm>
          )}

          {canSubmit && (
            <Popconfirm
              title="确认提交审批？"
              description="提交后将固化当前所属部门快照，并流转至主管审批。"
              onConfirm={() => submitMutation.mutate(expense.rowVersion)}
              okText="确认提交"
              cancelText="取消"
            >
              <Button
                type="primary"
                icon={<SendOutlined />}
                loading={submitMutation.isPending}
              >
                提交审批
              </Button>
            </Popconfirm>
          )}

          {canWithdraw && (
            <Popconfirm
              title="确认撤回该申请？"
              description="撤回后申请将变为终态，如需重新发起可复制为新草稿。"
              onConfirm={() => withdrawMutation.mutate(expense.rowVersion)}
              okText="确认撤回"
              cancelText="取消"
            >
              <Button
                danger
                icon={<RollbackOutlined />}
                loading={withdrawMutation.isPending}
              >
                撤回申请
              </Button>
            </Popconfirm>
          )}

          {canApprove && (
            <Popconfirm
              title="确认审批通过？"
              description={`金额：${formatCurrency(expense.amount, expense.currency)}`}
              onConfirm={() => approveMutation.mutate(expense.rowVersion)}
              okText="同意通过"
              cancelText="取消"
            >
              <Button
                type="primary"
                icon={<CheckOutlined />}
                loading={approveMutation.isPending}
              >
                审批通过
              </Button>
            </Popconfirm>
          )}

          {canReject && (
            <Button
              danger
              icon={<CloseOutlined />}
              onClick={() => setRejectModalOpen(true)}
            >
              驳回
            </Button>
          )}

          {canCopyAsDraft && (
            <Button icon={<CopyOutlined />} onClick={() => setFormMode('copy')}>
              复制为新草稿
            </Button>
          )}
        </Space>
      }
    >
      <div className="page-stack">
        {expense.status === 'PendingApproval' && isApplicant && hasPermission('expenses.approve') && (
          <Alert
            type="info"
            showIcon
            title="您是本单据的申请人，根据合规规则不可审批本人提交的费用申请。"
          />
        )}

        <Card title="基本信息">
          <ProDescriptions
            dataSource={expense}
            bordered
            column={{ xs: 1, sm: 2, lg: 3 }}
            columns={[
              { title: '申请编号', dataIndex: 'id' },
              { title: '申请人', dataIndex: 'applicantName' },
              { title: '提交部门（快照）', dataIndex: 'departmentNameSnapshot' },
              {
                title: '申请金额',
                render: () => <Typography.Text strong>{formatCurrency(expense.amount, expense.currency)}</Typography.Text>,
              },
              { title: '币种', dataIndex: 'currency' },
              { title: '当前状态', render: () => <StatusTag status={expense.status} /> },
              { title: '创建时间', render: () => formatDateTime(expense.createdAtUtc) },
              { title: '最后更新', render: () => formatDateTime(expense.updatedAtUtc) },
              { title: '提交时间', render: () => formatDateTime(expense.submittedAtUtc) },
              {
                title: '申请事由', span: 3,
                render: () => <div style={{ whiteSpace: 'pre-wrap' }}>{expense.reason}</div>,
              },
            ]}
          />
        </Card>

        <Card title="审批与操作时间线">
          {timelineQuery.isLoading ? (
            <Skeleton active paragraph={{ rows: 3 }} />
          ) : timelineQuery.isError ? (
            <Alert type="error" showIcon title="时间线加载失败" />
          ) : !timelineQuery.data?.length ? (
            <Empty description="暂无流转记录" />
          ) : (
            <Timeline
              items={timelineQuery.data.map((item) => ({
                key: item.id,
                color: ACTION_COLORS[item.action] ?? 'blue',
                children: (
                  <div>
                    <Space size="small" wrap>
                      <Typography.Text strong>
                        {ACTION_LABELS[item.action] ?? item.action}
                      </Typography.Text>
                      <Typography.Text type="secondary">操作人：{item.actorName}</Typography.Text>
                      <Typography.Text type="secondary">
                        {formatDateTime(item.createdAtUtc)}
                      </Typography.Text>
                    </Space>
                    {item.reason && (
                      <Typography.Paragraph type="secondary" style={{ marginTop: 4, marginBottom: 0 }}>
                        说明：{item.reason}
                      </Typography.Paragraph>
                    )}
                  </div>
                ),
              }))}
            />
          )}
        </Card>

        <ExpenseFormModal
          open={formMode !== null}
          editingExpense={formMode === 'edit' ? expense : null}
          initialCopyFrom={formMode === 'copy' ? expense : null}
          onClose={() => setFormMode(null)}
          onSuccess={formMode === 'copy' ? (created) => navigate(`/expenses/${created.id}`) : undefined}
        />

        <RejectExpenseModal
          open={rejectModalOpen}
          confirmLoading={rejectMutation.isPending}
          onCancel={() => setRejectModalOpen(false)}
          onConfirm={(reason) => rejectMutation.mutate({ rowVersion: expense.rowVersion, reason })}
        />
      </div>
    </PageContainer>
  );
};
