import React from 'react';
import { Typography } from 'antd';
import { ModalForm, ProFormTextArea } from '@ant-design/pro-components/form';
import type { ExpenseRequestDto } from './types';
import { formatCurrency } from '@/shared/format';

export interface RejectExpenseModalProps {
  open: boolean;
  target?: ExpenseRequestDto | null;
  confirmLoading: boolean;
  onCancel: () => void;
  onConfirm: (reason: string) => void;
}

/**
 * Shared rejection reason modal used by both ExpenseDetailPage and PendingApprovalPage.
 * Ensures form reset on close/conflict and handles validation rejection cleanly.
 */
export const RejectExpenseModal: React.FC<RejectExpenseModalProps> = ({
  open,
  target,
  confirmLoading,
  onCancel,
  onConfirm,
}) => {
  return (
    <ModalForm<{ reason: string }>
      title="驳回费用申请"
      open={open}
      width={520}
      modalProps={{ okText: '确认驳回', onCancel, destroyOnHidden: true }}
      submitter={{ submitButtonProps: { danger: true, loading: confirmLoading } }}
      onFinish={async ({ reason }) => onConfirm(reason.trim())}
    >
      {target && (
        <Typography.Paragraph type="secondary">
          申请人：{target.applicantName} · 金额：{formatCurrency(target.amount, target.currency)}
        </Typography.Paragraph>
      )}
      <ProFormTextArea
        label="驳回原因"
        name="reason"
        rules={[
          { required: true, message: '驳回申请必须填写原因' },
          { min: 2, message: '驳回原因至少 2 个字符' },
          { max: 1000, message: '驳回原因不能超过 1000 个字符' },
        ]}
        fieldProps={{ rows: 4, showCount: true, maxLength: 1000 }}
        placeholder="请填写清晰的驳回原因，便于申请人修改后重新发起"
      />
    </ModalForm>
  );
};
