import { ModalForm } from '@ant-design/pro-components/form';
import React, { useMemo, useState } from 'react';
import { Alert, App as AntdApp, Button, Form, Input, InputNumber, Switch } from 'antd';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { ApiError } from '@/api/client';
import { useDirtyGuard } from '@/shared/hooks/useDirtyGuard';
import { useI18n } from '@/shared/i18n';
import { applyApiFormError } from '@/shared/utils/formErrors';
import { systemApi } from '../api';
import { dictionariesKeys } from '../api/queryKeys';
import type { DictionaryItemDto } from '../types';

interface ItemFormValues {
  value: string;
  label: string;
  sortOrder: number;
  isActive: boolean;
}

export interface DictionaryItemModalProps {
  typeCode: string;
  editingItem: DictionaryItemDto | null;
  onClose: () => void;
  onReloadItem: () => Promise<void>;
}

const VALID_ITEM_FIELDS = new Set(['value', 'label', 'sortOrder', 'isActive']);

export const DictionaryItemModal: React.FC<DictionaryItemModalProps> = ({
  typeCode,
  editingItem,
  onClose,
  onReloadItem,
}) => {
  const { message } = AntdApp.useApp();
  const { t } = useI18n();
  const qc = useQueryClient();
  const [form] = Form.useForm<ItemFormValues>();
  const watchedIsActive = Form.useWatch('isActive', form);
  const [conflictMessage, setConflictMessage] = useState<string | null>(null);
  const [isDirty, setIsDirty] = useState(false);

  useDirtyGuard(isDirty);

  const initialValues = useMemo<ItemFormValues>(
    () =>
      editingItem
        ? {
            value: editingItem.value,
            label: editingItem.label,
            sortOrder: editingItem.sortOrder,
            isActive: editingItem.isActive,
          }
        : {
            value: '',
            label: '',
            sortOrder: 0,
            isActive: true,
          },
    [editingItem],
  );

  const isDeactivating = Boolean(editingItem && editingItem.isActive && watchedIsActive === false);

  const referencesQuery = useQuery({
    queryKey: dictionariesKeys.references(typeCode, editingItem?.id ?? null),
    queryFn: ({ signal }) =>
      systemApi.getDictionaryItemReferences(typeCode, editingItem!.id, signal),
    enabled: Boolean(editingItem?.id && editingItem.isActive),
    staleTime: 10_000,
    retry: false,
  });

  const saveMutation = useMutation({
    mutationFn: (vals: ItemFormValues) =>
      editingItem
        ? systemApi.updateDictionaryItem(typeCode, editingItem.id, {
            rowVersion: editingItem.rowVersion,
            label: vals.label,
            sortOrder: vals.sortOrder,
            isActive: vals.isActive,
          })
        : systemApi.createDictionaryItem(typeCode, vals),
    onSuccess: async () => {
      message.success(editingItem ? t('system.dictItemUpdated') : t('system.dictItemCreated'));
      setConflictMessage(null);
      setIsDirty(false);
      onClose();
      await qc.invalidateQueries({ queryKey: dictionariesKeys.all });
    },
    onError: (err) => {
      if (err instanceof ApiError && err.status === 409) {
        setConflictMessage(err.localizedMessage || t('system.dictConflictDesc'));
        return;
      }
      applyApiFormError(form, err, {
        validFields: VALID_ITEM_FIELDS,
        fallbackMessage: t('system.dictItemSaveFailed'),
      });
    },
  });

  const handleReloadConflict = async () => {
    setConflictMessage(null);
    setIsDirty(false);
    await onReloadItem();
  };

  return (
    <ModalForm<ItemFormValues>
      title={editingItem ? t('system.dictEditItem') : t('system.dictAddItem')}
      open
      form={form}
      width={520}
      initialValues={initialValues}
      onValuesChange={() => setIsDirty(true)}
      modalProps={{
        okText: t('common.save'),
        cancelText: t('common.cancel'),
        onCancel: () => {
          setIsDirty(false);
          onClose();
        },
      }}
      submitter={{ submitButtonProps: { loading: saveMutation.isPending } }}
      onFinish={async (vals) => {
        setConflictMessage(null);
        saveMutation.mutate(vals);
      }}
    >
      {conflictMessage && (
        <Alert
          type="warning"
          showIcon
          style={{ marginBottom: 16 }}
          title={t('system.dictConflictTitle')}
          description={conflictMessage}
          action={
            <Button
              size="small"
              data-testid="dict-conflict-reload-btn"
              onClick={() => void handleReloadConflict()}
            >
              {t('common.reload')}
            </Button>
          }
        />
      )}
      {isDeactivating && (
        <Alert
          type="warning"
          showIcon
          style={{ marginBottom: 16 }}
          data-testid="dict-deactivate-warning"
          title={t('system.dictDeactivateTitle')}
          description={
            referencesQuery.data && referencesQuery.data.referenceCount > 0
              ? t('system.dictDeactivateWithRefs', {
                  count: referencesQuery.data.referenceCount,
                })
              : t('system.dictDeactivateNoRefs')
          }
        />
      )}
      <Form.Item
        label={t('system.dictItemValue')}
        name="value"
        extra={editingItem ? t('system.dictItemValueImmutable') : undefined}
        rules={[{ required: true, message: t('system.dictItemValueRequired') }]}
      >
        <Input
          disabled={Boolean(editingItem)}
          placeholder={t('system.dictItemValuePlaceholder')}
        />
      </Form.Item>
      <Form.Item
        label={t('system.dictItemLabel')}
        name="label"
        rules={[{ required: true, message: t('system.dictItemLabelRequired') }]}
      >
        <Input placeholder={t('system.dictItemLabelPlaceholder')} />
      </Form.Item>
      <Form.Item label={t('system.dictItemSortOrder')} name="sortOrder">
        <InputNumber style={{ width: '100%' }} min={0} max={9999} />
      </Form.Item>
      <Form.Item
        label={t('system.dictItemIsActive')}
        name="isActive"
        valuePropName="checked"
      >
        <Switch data-testid="dict-item-active-switch" />
      </Form.Item>
    </ModalForm>
  );
};
