import React, { useEffect } from 'react';
import { Form, Input, Modal, Typography } from 'antd';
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
  const [form] = Form.useForm<{ reason: string }>();

  useEffect(() => {
    if (!open) {
      form.resetFields();
    }
  }, [open, form]);

  const handleOk = async () => {
    try {
      const values = await form.validateFields();
      onConfirm(values.reason.trim());
    } catch {
      // AntD Form displays validation messages inline
    }
  };

  return (
    <Modal
      title="驳回费用申请"
      open={open}
      onOk={() => void handleOk()}
      onCancel={() => {
        form.resetFields();
        onCancel();
      }}
      confirmLoading={confirmLoading}
      okText="确认驳回"
      okButtonProps={{ danger: true }}
      cancelText="取消"
      destroyOnHidden
    >
      {target && (
        <div style={{ marginBottom: 12 }}>
          <Typography.Text type="secondary">
            申请人：{target.applicantName} · 金额：{formatCurrency(target.amount, target.currency)}
          </Typography.Text>
        </div>
      )}
      <Form<{ reason: string }> form={form} layout="vertical">
        <Form.Item
          label="驳回原因"
          name="reason"
          rules={[
            { required: true, message: '驳回申请必须填写原因' },
            { min: 2, message: '驳回原因至少 2 个字符' },
            { max: 1000, message: '驳回原因不能超过 1000 个字符' },
          ]}
        >
          <Input.TextArea
            rows={4}
            showCount
            maxLength={1000}
            placeholder="请填写清晰的驳回原因，便于申请人修改后重新发起"
          />
        </Form.Item>
      </Form>
    </Modal>
  );
};
