import React, { useEffect, useState } from 'react';
import { Alert, App as AntdApp, Form, Input, Modal, Select } from 'antd';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { expenseApi } from './api';
import { ApiError } from '@/api/client';
import type { CurrencyCode } from '@/api/types';
import type { ExpenseRequestDto } from './types';
import { CURRENCY_OPTIONS, isValidDecimalAmount } from '@/shared/format';
import { expensesKeys } from './queryKeys';
import { dashboardKeys } from '@/features/dashboard/queryKeys';

interface ExpenseFormValues {
  amount: string;
  currency: CurrencyCode;
  reason: string;
}

export interface ExpenseFormModalProps {
  open: boolean;
  editingExpense?: ExpenseRequestDto | null;
  initialCopyFrom?: ExpenseRequestDto | null;
  onClose: () => void;
  onSuccess?: (expense: ExpenseRequestDto) => void;
}

const VALID_FIELD_NAMES = new Set<keyof ExpenseFormValues>(['amount', 'currency', 'reason']);

export const ExpenseFormModal: React.FC<ExpenseFormModalProps> = ({
  open,
  editingExpense,
  initialCopyFrom,
  onClose,
  onSuccess,
}) => {
  const [form] = Form.useForm<ExpenseFormValues>();
  const [errorMessage, setErrorMessage] = useState<string | null>(null);
  const [prevOpen, setPrevOpen] = useState(open);
  const { message } = AntdApp.useApp();
  const qc = useQueryClient();

  if (open !== prevOpen) {
    setPrevOpen(open);
    if (open) {
      setErrorMessage(null);
    }
  }

  const isEdit = Boolean(editingExpense);

  useEffect(() => {
    if (open) {
      const source = editingExpense ?? initialCopyFrom;
      if (source) {
        form.setFieldsValue({
          amount: source.amount,
          currency: source.currency,
          reason: source.reason,
        });
      } else {
        form.setFieldsValue({
          amount: '',
          currency: 'CNY',
          reason: '',
        });
      }
    }
  }, [open, editingExpense, initialCopyFrom, form]);

  const mutation = useMutation({
    mutationFn: async ({
      values,
      targetEdit,
    }: {
      values: ExpenseFormValues;
      targetEdit: ExpenseRequestDto | null | undefined;
    }) => {
      const normalizedAmount = values.amount.trim();
      const normalizedReason = values.reason.trim();
      if (targetEdit) {
        return expenseApi.update(targetEdit.id, {
          amount: normalizedAmount,
          currency: values.currency,
          reason: normalizedReason,
          rowVersion: targetEdit.rowVersion,
        });
      }
      return expenseApi.create({
        amount: normalizedAmount,
        currency: values.currency,
        reason: normalizedReason,
      });
    },
    onSuccess: async (saved, variables) => {
      message.success(variables.targetEdit ? '草稿已更新' : '费用申请草稿已创建');
      await Promise.all([
        qc.invalidateQueries({ queryKey: expensesKeys.all }),
        qc.invalidateQueries({ queryKey: dashboardKeys.all }),
        qc.invalidateQueries({ queryKey: expensesKeys.detail(saved.id) }),
      ]);
      onSuccess?.(saved);
      onClose();
    },
    onError: (err) => {
      if (err instanceof ApiError) {
        if (err.fieldErrors) {
          const mapped = Object.entries(err.fieldErrors)
            .map(([field, messages]) => ({
              name: (field.charAt(0).toLowerCase() + field.slice(1)) as keyof ExpenseFormValues,
              errors: messages,
            }))
            .filter((item) => VALID_FIELD_NAMES.has(item.name));
          if (mapped.length > 0) {
            form.setFields(mapped);
          }
        }
        setErrorMessage(err.problem?.detail || err.problem?.title || err.message);
      } else {
        setErrorMessage('保存失败，请稍后重试');
      }
    },
  });

  const handleOk = async () => {
    try {
      const values = await form.validateFields();
      setErrorMessage(null);
      mutation.mutate({ values, targetEdit: editingExpense });
    } catch {
      // Validation errors rendered inline by Form
    }
  };

  return (
    <Modal
      title={isEdit ? '编辑费用申请草稿' : initialCopyFrom ? '复制为新草稿' : '新建费用申请'}
      open={open}
      onOk={() => void handleOk()}
      onCancel={onClose}
      confirmLoading={mutation.isPending}
      okText="保存草稿"
      cancelText="取消"
      destroyOnHidden
    >
      {errorMessage && (
        <Alert type="error" showIcon message={errorMessage} style={{ marginBottom: 16 }} />
      )}
      <Form<ExpenseFormValues>
        form={form}
        layout="vertical"
        initialValues={{ currency: 'CNY' }}
      >
        <Form.Item
          label="币种"
          name="currency"
          rules={[{ required: true, message: '请选择币种' }]}
        >
          <Select
            options={CURRENCY_OPTIONS.map((opt) => ({
              label: opt.label,
              value: opt.value,
            }))}
          />
        </Form.Item>

        <Form.Item
          label="申请金额"
          name="amount"
          extra="请输入大于 0 的十进制金额，最多保留 2 位小数（例如：1280.50）"
          rules={[
            { required: true, message: '请输入申请金额' },
            {
              validator: (_, value: string | undefined) => {
                if (!value || isValidDecimalAmount(value)) {
                  return Promise.resolve();
                }
                return Promise.reject(
                  new Error('金额必须大于 0，最多 2 位小数且不超过 100,000,000.00'),
                );
              },
            },
          ]}
        >
          <Input placeholder="例如：1280.50" inputMode="decimal" />
        </Form.Item>

        <Form.Item
          label="申请事由"
          name="reason"
          rules={[
            { required: true, message: '请输入申请事由' },
            { min: 2, message: '申请事由至少 2 个字符' },
            { max: 1000, message: '申请事由不能超过 1000 个字符' },
          ]}
        >
          <Input.TextArea
            rows={4}
            showCount
            maxLength={1000}
            placeholder="请详细说明费用用途、发生时间与关联项目"
          />
        </Form.Item>
      </Form>
    </Modal>
  );
};
