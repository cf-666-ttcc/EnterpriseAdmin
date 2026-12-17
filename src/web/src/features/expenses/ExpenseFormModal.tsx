import { ModalForm } from '@ant-design/pro-components/form';
import React, { useEffect, useState } from 'react';
import { Alert, App as AntdApp, Form, Input, Select } from 'antd';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { expenseApi } from './api';
import { applyApiFormError } from '@/shared/formErrors';
import type { CurrencyCode } from '@/api/types';
import type { ExpenseRequestDto } from './types';
import { getCurrencyOptions, isValidDecimalAmount } from '@/shared/format';
import { useI18n } from '@/shared/i18n';
import { expensesKeys } from './queryKeys';
import { dashboardKeys } from './dashboardApi';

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
  const { t } = useI18n();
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
      message.success(variables.targetEdit ? t('expenses.form.updated') : t('expenses.form.created'));
      await Promise.all([
        qc.invalidateQueries({ queryKey: expensesKeys.all }),
        qc.invalidateQueries({ queryKey: dashboardKeys.all }),
        qc.invalidateQueries({ queryKey: expensesKeys.detail(saved.id) }),
      ]);
      onSuccess?.(saved);
      onClose();
    },
    onError: (err) => {
      const applied = applyApiFormError(form, err, {
        validFields: VALID_FIELD_NAMES,
        fallbackMessage: t('expenses.form.saveError'),
      });
      setErrorMessage(applied.bannerMessage);
    },
  });

  return (
    <ModalForm<ExpenseFormValues>
      title={isEdit ? t('expenses.form.edit') : initialCopyFrom ? t('expenses.action.copy') : t('expenses.form.create')}
      open={open}
      width={520}
      form={form}
      modalProps={{ okText: t('expenses.form.save'), onCancel: onClose, destroyOnHidden: true }}
      submitter={{ submitButtonProps: { loading: mutation.isPending } }}
      onFinish={async (values) => {
        setErrorMessage(null);
        mutation.mutate({ values, targetEdit: editingExpense });
      }}
    >
      {errorMessage && (
        <Alert type="error" showIcon title={errorMessage} style={{ marginBottom: 16 }} />
      )}
      <Form.Item
        label={t('expenses.field.currency')}
        name="currency"
        rules={[{ required: true, message: t('expenses.form.currencyRequired') }]}
      >
        <Select options={getCurrencyOptions(t)} />
      </Form.Item>

      <Form.Item
        label={t('expenses.field.amount')}
        name="amount"
        extra={t('expenses.form.amountHint')}
        rules={[
          { required: true, message: t('expenses.form.amountRequired') },
          {
            validator: (_, value: string | undefined) => {
              if (!value || isValidDecimalAmount(value)) {
                return Promise.resolve();
              }
              return Promise.reject(
                new Error(t('expenses.form.amountInvalid')),
              );
            },
          },
        ]}
      >
        <Input placeholder={t('expenses.form.amountExample')} inputMode="decimal" />
      </Form.Item>

      <Form.Item
        label={t('expenses.field.reason')}
        name="reason"
        rules={[
          { required: true, message: t('expenses.form.reasonRequired') },
          { min: 2, message: t('expenses.form.reasonMin') },
          { max: 1000, message: t('expenses.form.reasonMax') },
        ]}
      >
        <Input.TextArea
          rows={4}
          showCount
          maxLength={1000}
          placeholder={t('expenses.form.reasonHint')}
        />
      </Form.Item>
    </ModalForm>
  );
};
