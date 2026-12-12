import React, { useState } from 'react';
import {
  Alert,
  App as AntdApp,
  Button,
  Card,
  Descriptions,
  Empty,
  Form,
  Input,
  Modal,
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
  EditOutlined,
  ReloadOutlined,
  RollbackOutlined,
  SendOutlined,
} from '@ant-design/icons';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useNavigate, useParams } from 'react-router-dom';
import { expenseApi } from '@/api/endpoints';
import { ApiError } from '@/api/client';
import { useAuth } from '@/app/AuthContext';
import { formatCurrency, formatDateTime } from '@/shared/format';
import { StatusTag } from '@/shared/StatusTag';
import { ExpenseFormModal } from './ExpenseFormModal';

const ACTION_LABELS: Record<string, string> = {
  Created: '创建草稿',
  Updated: '编辑草稿',
  Submitted: '提交审批',
  Approved: '审批通过',
  Rejected: '审批驳回',
  Withdrawn: '申请人撤回',
};

const ACTION_COLORS: Record<string, string> = {
  Created: 'gray',
  Updated: 'blue',
  Submitted: 'blue',
  Approved: 'green',
  Rejected: 'red',
  Withdrawn: 'orange',
};

export const ExpenseDetailPage: React.FC = () => {
  const { id } = useParams<{ id: string }>();
  const navigate = useNavigate();
  const { user, hasPermission } = useAuth();
  const { message } = AntdApp.useApp();
  const qc = useQueryClient();

  const [editModalOpen, setEditModalOpen] = useState(false);
  const [copyModalOpen, setCopyModalOpen] = useState(false);
  const [rejectModalOpen, setRejectModalOpen] = useState(false);
  const [rejectForm] = Form.useForm<{ reason: string }>();

  const detailQuery = useQuery({
    queryKey: ['expense', id],
    queryFn: ({ signal }) => expenseApi.getById(id!, signal),
    enabled: Boolean(id),
  });

  const timelineQuery = useQuery({
    queryKey: ['expense', id, 'timeline'],
    queryFn: ({ signal }) => expenseApi.getTimeline(id!, signal),
    enabled: Boolean(id) && detailQuery.isSuccess,
  });

  const invalidateAll = async () => {
    await Promise.all([
      qc.invalidateQueries({ queryKey: ['expense', id] }),
      qc.invalidateQueries({ queryKey: ['expense', id, 'timeline'] }),
      qc.invalidateQueries({ queryKey: ['expenses'] }),
      qc.invalidateQueries({ queryKey: ['dashboard'] }),
    ]);
  };

  const submitMutation = useMutation({
    mutationFn: () =>
      expenseApi.submit(id!, { rowVersion: detailQuery.data!.rowVersion }),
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
    mutationFn: () =>
      expenseApi.withdraw(id!, { rowVersion: detailQuery.data!.rowVersion }),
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
    mutationFn: () =>
      expenseApi.approve(id!, { rowVersion: detailQuery.data!.rowVersion }),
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
    mutationFn: (reason: string) =>
      expenseApi.reject(id!, {
        rowVersion: detailQuery.data!.rowVersion,
        reason,
      }),
    onSuccess: async () => {
      message.success('已驳回该费用申请');
      setRejectModalOpen(false);
      rejectForm.resetFields();
      await invalidateAll();
    },
    onError: (err) => {
      if (err instanceof ApiError && err.status === 409) {
        setRejectModalOpen(false);
        void invalidateAll();
      }
    },
  });

  if (detailQuery.isLoading) {
    return (
      <Card>
        <Skeleton active paragraph={{ rows: 6 }} />
      </Card>
    );
  }

  if (detailQuery.isError) {
    const err = detailQuery.error;
    const isNotFound = err instanceof ApiError && err.status === 404;
    return (
      <Space direction="vertical" size="middle" style={{ width: '100%' }}>
        <Button icon={<ArrowLeftOutlined />} onClick={() => navigate(-1)}>
          返回
        </Button>
        <Alert
          type={isNotFound ? 'warning' : 'error'}
          showIcon
          message={isNotFound ? '申请不存在或您无权查看' : '加载费用申请详情失败'}
          description={err instanceof Error ? err.message : '请稍后重试'}
          action={
            !isNotFound ? (
              <Button size="small" onClick={() => void detailQuery.refetch()}>
                重试
              </Button>
            ) : undefined
          }
        />
      </Space>
    );
  }

  const expense = detailQuery.data;
  if (!expense) {
    return <Empty description="未找到费用申请" />;
  }

  const isApplicant = expense.applicantId === user?.id;
  const isTerminal =
    expense.status === 'Approved' ||
    expense.status === 'Rejected' ||
    expense.status === 'Withdrawn';

  const canEdit = expense.status === 'Draft' && isApplicant && hasPermission('expenses.create');
  const canSubmit = expense.status === 'Draft' && isApplicant && hasPermission('expenses.create');
  const canWithdraw =
    expense.status === 'PendingApproval' && isApplicant && hasPermission('expenses.create');
  // Prohibition on self-approval even if applicant is also a manager
  const canApproveOrReject =
    expense.status === 'PendingApproval' &&
    !isApplicant &&
    hasPermission('expenses.approve');
  const canCopyAsDraft = isTerminal && isApplicant && hasPermission('expenses.create');

  const handleRejectConfirm = async () => {
    const values = await rejectForm.validateFields();
    rejectMutation.mutate(values.reason.trim());
  };

  return (
    <Space direction="vertical" size="large" style={{ width: '100%' }}>
      <div
        style={{
          display: 'flex',
          justifyContent: 'space-between',
          alignItems: 'center',
          flexWrap: 'wrap',
          gap: 12,
        }}
      >
        <Space>
          <Button icon={<ArrowLeftOutlined />} onClick={() => navigate('/expenses')}>
            返回列表
          </Button>
          <Typography.Title level={4} style={{ margin: 0 }}>
            费用申请详情
          </Typography.Title>
          <StatusTag status={expense.status} />
        </Space>

        <Space wrap>
          <Button
            icon={<ReloadOutlined />}
            onClick={() => void invalidateAll()}
            loading={detailQuery.isFetching}
          >
            刷新状态
          </Button>

          {canEdit && (
            <Button icon={<EditOutlined />} onClick={() => setEditModalOpen(true)}>
              编辑草稿
            </Button>
          )}

          {canSubmit && (
            <Popconfirm
              title="确认提交审批？"
              description="提交后将固化当前所属部门快照，并流转至主管审批。"
              onConfirm={() => submitMutation.mutate()}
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
              onConfirm={() => withdrawMutation.mutate()}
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

          {canApproveOrReject && (
            <>
              <Popconfirm
                title="确认审批通过？"
                description={`金额：${formatCurrency(expense.amount, expense.currency)}`}
                onConfirm={() => approveMutation.mutate()}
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
              <Button
                danger
                icon={<CloseOutlined />}
                onClick={() => setRejectModalOpen(true)}
              >
                驳回
              </Button>
            </>
          )}

          {canCopyAsDraft && (
            <Button icon={<CopyOutlined />} onClick={() => setCopyModalOpen(true)}>
              复制为新草稿
            </Button>
          )}
        </Space>
      </div>

      {expense.status === 'PendingApproval' && isApplicant && hasPermission('expenses.approve') && (
        <Alert
          type="info"
          showIcon
          message="您是本单据的申请人，根据合规规则不可审批本人提交的费用申请。"
        />
      )}

      <Card title="基本信息">
        <Descriptions bordered column={{ xs: 1, sm: 2, lg: 3 }}>
          <Descriptions.Item label="申请编号">{expense.id}</Descriptions.Item>
          <Descriptions.Item label="申请人">{expense.applicantName}</Descriptions.Item>
          <Descriptions.Item label="提交部门（快照）">
            {expense.departmentNameSnapshot}
          </Descriptions.Item>
          <Descriptions.Item label="申请金额">
            <Typography.Text strong style={{ fontSize: 16 }}>
              {formatCurrency(expense.amount, expense.currency)}
            </Typography.Text>
          </Descriptions.Item>
          <Descriptions.Item label="币种">{expense.currency}</Descriptions.Item>
          <Descriptions.Item label="当前状态">
            <StatusTag status={expense.status} />
          </Descriptions.Item>
          <Descriptions.Item label="创建时间">
            {formatDateTime(expense.createdAtUtc)}
          </Descriptions.Item>
          <Descriptions.Item label="最后更新">
            {formatDateTime(expense.updatedAtUtc)}
          </Descriptions.Item>
          <Descriptions.Item label="提交时间">
            {formatDateTime(expense.submittedAtUtc)}
          </Descriptions.Item>
          <Descriptions.Item label="申请事由" span={3}>
            <div style={{ whiteSpace: 'pre-wrap' }}>{expense.reason}</div>
          </Descriptions.Item>
        </Descriptions>
      </Card>

      <Card title="审批与操作时间线">
        {timelineQuery.isLoading ? (
          <Skeleton active paragraph={{ rows: 3 }} />
        ) : timelineQuery.isError ? (
          <Alert type="error" showIcon message="时间线加载失败" />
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
                    <div style={{ marginTop: 4, color: '#595959' }}>说明：{item.reason}</div>
                  )}
                </div>
              ),
            }))}
          />
        )}
      </Card>

      <ExpenseFormModal
        open={editModalOpen}
        editingExpense={expense}
        onClose={() => setEditModalOpen(false)}
      />

      <ExpenseFormModal
        open={copyModalOpen}
        initialCopyFrom={expense}
        onClose={() => setCopyModalOpen(false)}
        onSuccess={(created) => navigate(`/expenses/${created.id}`)}
      />

      <Modal
        title="驳回费用申请"
        open={rejectModalOpen}
        onOk={handleRejectConfirm}
        onCancel={() => {
          setRejectModalOpen(false);
          rejectForm.resetFields();
        }}
        confirmLoading={rejectMutation.isPending}
        okText="确认驳回"
        okButtonProps={{ danger: true }}
        cancelText="取消"
        destroyOnClose
      >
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
            <Input.TextArea
              rows={4}
              showCount
              maxLength={500}
              placeholder="请填写清晰的驳回原因，便于申请人修改后重新发起"
            />
          </Form.Item>
        </Form>
      </Modal>
    </Space>
  );
};
