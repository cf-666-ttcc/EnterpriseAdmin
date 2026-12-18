import React from 'react';
import { Typography } from 'antd';
import { ModalForm, ProFormTextArea } from '@ant-design/pro-components/form';
import type { ExpenseRequestDto } from '../types';
import { formatCurrency } from '@/shared/utils/format';
import { useI18n } from '@/shared/i18n';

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
  const { t } = useI18n();
  return (
    <ModalForm<{ reason: string }>
      title={t('expenses.reject.title')}
      open={open}
      width={520}
      modalProps={{ okText: t('expenses.reject.confirm'), onCancel, destroyOnHidden: true }}
      submitter={{ submitButtonProps: { danger: true, loading: confirmLoading } }}
      onFinish={async ({ reason }) => onConfirm(reason.trim())}
    >
      {target && (
        <Typography.Paragraph type="secondary">
          {t('expenses.summary.applicant', { name: target.applicantName })} · {t('expenses.summary.amount', {
            amount: formatCurrency(target.amount, target.currency),
          })}
        </Typography.Paragraph>
      )}
      <ProFormTextArea
        label={t('expenses.reject.reason')}
        name="reason"
        rules={[
          { required: true, message: t('expenses.reject.required') },
          { min: 2, message: t('expenses.reject.min') },
          { max: 1000, message: t('expenses.reject.max') },
        ]}
        fieldProps={{ rows: 4, showCount: true, maxLength: 1000 }}
        placeholder={t('expenses.reject.hint')}
      />
    </ModalForm>
  );
};
