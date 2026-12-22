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
import { expenseApi } from '../api';
import { ApiError } from '@/api/client';
import { useAuth } from '@/app/providers/AuthContext';
import { BUTTON_CODES } from '../constants/buttonCodes';
import { formatCurrency, formatDateTime } from '@/shared/utils/format';
import { useI18n } from '@/shared/i18n';
import { useRegisterAgentContext } from '@/shared/agent/context';
import { expensesKeys } from '../api/queryKeys';
import { dashboardKeys } from '../api/dashboard';
import { RejectExpenseModal } from '../components/RejectExpenseModal';
import { StatusTag } from '../components/StatusTag';
import { ExpenseFormModal } from '../components/ExpenseFormModal';

const ACTION_META: Record<string, { labelKey: string; color: string }> = {
  Created: { labelKey: 'expenses.timeline.created', color: 'gray' },
  Updated: { labelKey: 'expenses.timeline.updated', color: 'blue' },
  Submitted: { labelKey: 'expenses.timeline.submitted', color: 'blue' },
  Approved: { labelKey: 'expenses.timeline.approved', color: 'green' },
  Rejected: { labelKey: 'expenses.timeline.rejected', color: 'red' },
  Withdrawn: { labelKey: 'expenses.timeline.withdrawn', color: 'orange' },
  Deleted: { labelKey: 'expenses.timeline.deleted', color: 'red' },
};

export const ExpenseDetailPage: React.FC = () => {
  const { t } = useI18n();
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

  useRegisterAgentContext(
    detailQuery.data
      ? {
          moduleKey: 'expenses',
          routePath: `/expenses/${detailQuery.data.id}`,
          entityType: 'ExpenseRequest',
          entityId: detailQuery.data.id,
          title: `${detailQuery.data.amount} ${detailQuery.data.currency}`,
        }
      : null,
  );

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
      message.success(t('expenses.message.submitted'));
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
      message.success(t('expenses.message.withdrawn'));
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
    mutationFn: ({ rowVersion, reason }: { rowVersion: string; reason: string }) =>
      expenseApi.reject(id!, { rowVersion, reason }),
    onSuccess: async () => {
      message.success(t('expenses.message.rejected'));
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
      message.success(t('expenses.message.deleted'));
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
      <PageContainer title={<h1>{t('expenses.detail.title')}</h1>}>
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
        title={<h1>{t('expenses.detail.title')}</h1>}
        extra={
          <Button icon={<ArrowLeftOutlined />} onClick={() => navigate('/expenses')}>
            {t('expenses.detail.back')}
          </Button>
        }
      >
        <Card>
          <Empty
            image={Empty.PRESENTED_IMAGE_SIMPLE}
            description={isNotFound ? t('expenses.detail.unavailable') : t('expenses.detail.loadError')}
          >
            {!isNotFound && (
              <Button size="small" onClick={() => void detailQuery.refetch()}>
                {t('expenses.action.retry')}
              </Button>
            )}
          </Empty>
        </Card>
      </PageContainer>
    );
  }

  const expense = detailQuery.data;
  if (!expense) {
    return (
      <PageContainer title={<h1>{t('expenses.detail.title')}</h1>}>
        <Card>
          <Empty description={t('expenses.detail.empty')} />
        </Card>
      </PageContainer>
    );
  }

  const amount = formatCurrency(expense.amount, expense.currency);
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
    canEdit && t('expenses.action.editDraft'),
    canSubmit && t('expenses.action.submit'),
    canDelete && t('expenses.action.deleteDraft'),
    canWithdraw && t('expenses.action.withdraw'),
    canApprove && t('expenses.action.approve'),
    canReject && t('expenses.action.reject'),
    canCopyAsDraft && t('expenses.action.copy'),
  ].filter(Boolean) as string[];

  return (
    <PageContainer
      title={<h1>{t('expenses.detail.title')}</h1>}
      subTitle={t('expenses.detail.number', { id: expense.id.slice(0, 8) })}
      tags={<StatusTag status={expense.status} />}
      content={
        <Space size="middle" wrap>
          <span>{t('expenses.summary.applicant', { name: expense.applicantName })}</span>
          <span>{t('expenses.summary.department', { name: expense.departmentNameSnapshot })}</span>
          <span>{t('expenses.summary.amount', { amount })}</span>
          <Typography.Text type="secondary">
            {t('expenses.detail.available', {
              actions: availableActionSummary.length > 0 ? availableActionSummary.join(' / ') : t('expenses.detail.readOnly'),
            })}
          </Typography.Text>
        </Space>
      }
      extra={
        <Space wrap>
          <Button icon={<ArrowLeftOutlined />} onClick={() => navigate('/expenses')}>
            {t('expenses.detail.back')}
          </Button>
          <Button
            icon={<ReloadOutlined />}
            onClick={() => void refreshDetailOnly()}
            loading={detailQuery.isFetching || timelineQuery.isFetching}
          >
            {t('expenses.detail.refresh')}
          </Button>

          {canEdit && (
            <Button icon={<EditOutlined />} onClick={() => setFormMode('edit')}>
              {t('expenses.action.editDraft')}
            </Button>
          )}

          {canDelete && (
            <Popconfirm
              title={t('expenses.confirm.delete')}
              description={t('expenses.detail.deleteHint')}
              onConfirm={() => deleteMutation.mutate(expense.rowVersion)}
              okText={t('expenses.confirm.deleteButton')}
              cancelText={t('expenses.action.cancel')}
            >
              <Button
                danger
                icon={<DeleteOutlined />}
                loading={deleteMutation.isPending}
              >
                {t('expenses.action.deleteDraft')}
              </Button>
            </Popconfirm>
          )}

          {canSubmit && (
            <Popconfirm
              title={t('expenses.confirm.submit')}
              description={t('expenses.confirm.submitHint')}
              onConfirm={() => submitMutation.mutate(expense.rowVersion)}
              okText={t('expenses.confirm.submitButton')}
              cancelText={t('expenses.action.cancel')}
            >
              <Button
                type="primary"
                icon={<SendOutlined />}
                loading={submitMutation.isPending}
              >
                {t('expenses.action.submit')}
              </Button>
            </Popconfirm>
          )}

          {canWithdraw && (
            <Popconfirm
              title={t('expenses.confirm.withdraw')}
              description={t('expenses.confirm.withdrawHint')}
              onConfirm={() => withdrawMutation.mutate(expense.rowVersion)}
              okText={t('expenses.confirm.withdrawButton')}
              cancelText={t('expenses.action.cancel')}
            >
              <Button
                danger
                icon={<RollbackOutlined />}
                loading={withdrawMutation.isPending}
              >
                {t('expenses.action.withdraw')}
              </Button>
            </Popconfirm>
          )}

          {canApprove && (
            <Popconfirm
              title={t('expenses.confirm.approve')}
              description={t('expenses.summary.amount', { amount })}
              onConfirm={() => approveMutation.mutate(expense.rowVersion)}
              okText={t('expenses.confirm.approveButton')}
              cancelText={t('expenses.action.cancel')}
            >
              <Button
                type="primary"
                icon={<CheckOutlined />}
                loading={approveMutation.isPending}
              >
                {t('expenses.action.approve')}
              </Button>
            </Popconfirm>
          )}

          {canReject && (
            <Button
              danger
              icon={<CloseOutlined />}
              onClick={() => setRejectModalOpen(true)}
            >
              {t('expenses.action.reject')}
            </Button>
          )}

          {canCopyAsDraft && (
            <Button icon={<CopyOutlined />} onClick={() => setFormMode('copy')}>
              {t('expenses.action.copy')}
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
            title={t('expenses.detail.ownRequest')}
          />
        )}

        <Card title={t('expenses.detail.info')}>
          <ProDescriptions
            dataSource={expense}
            bordered
            column={{ xs: 1, sm: 2, lg: 3 }}
            columns={[
              { title: t('expenses.detail.id'), dataIndex: 'id' },
              { title: t('expenses.field.applicant'), dataIndex: 'applicantName' },
              { title: t('expenses.detail.department'), dataIndex: 'departmentNameSnapshot' },
              {
                title: t('expenses.field.amount'),
                render: () => <Typography.Text strong>{amount}</Typography.Text>,
              },
              { title: t('expenses.field.currency'), dataIndex: 'currency' },
              { title: t('expenses.detail.status'), render: () => <StatusTag status={expense.status} /> },
              { title: t('expenses.field.created'), render: () => formatDateTime(expense.createdAtUtc) },
              { title: t('expenses.detail.updated'), render: () => formatDateTime(expense.updatedAtUtc) },
              { title: t('expenses.field.submitted'), render: () => formatDateTime(expense.submittedAtUtc) },
              {
                title: t('expenses.field.reason'), span: 3,
                render: () => <div style={{ whiteSpace: 'pre-wrap' }}>{expense.reason}</div>,
              },
            ]}
          />
        </Card>

        <Card title={t('expenses.timeline.title')}>
          {timelineQuery.isLoading ? (
            <Skeleton active paragraph={{ rows: 3 }} />
          ) : timelineQuery.isError ? (
            <Empty description={t('expenses.timeline.loadError')} />
          ) : !timelineQuery.data?.length ? (
            <Empty description={t('expenses.timeline.empty')} />
          ) : (
            <Timeline
              items={timelineQuery.data.map((item) => {
                const meta = ACTION_META[item.action];
                return {
                  key: item.id,
                  color: meta?.color ?? 'blue',
                  children: (
                    <div>
                      <Space size="small" wrap>
                        <Typography.Text strong>{meta ? t(meta.labelKey) : item.action}</Typography.Text>
                        <Typography.Text type="secondary">
                          {t('expenses.timeline.actor', { name: item.actorName })}
                        </Typography.Text>
                        <Typography.Text type="secondary">
                          {formatDateTime(item.createdAtUtc)}
                        </Typography.Text>
                      </Space>
                      {item.reason && (
                        <Typography.Paragraph type="secondary" style={{ marginTop: 4, marginBottom: 0 }}>
                          {t('expenses.timeline.reason', { reason: item.reason })}
                        </Typography.Paragraph>
                      )}
                    </div>
                  ),
                };
              })}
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
