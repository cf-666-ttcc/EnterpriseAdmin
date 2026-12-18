import { ModalForm } from '@ant-design/pro-components/form';
import React, { useState } from 'react';
import { App as AntdApp, Form, Input } from 'antd';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { useDirtyGuard } from '@/shared/hooks/useDirtyGuard';
import { useI18n } from '@/shared/i18n';
import { applyApiFormError } from '@/shared/utils/formErrors';
import { systemApi } from '../api';
import { dictionariesKeys } from '../api/queryKeys';

interface DictionaryTypeFormValues {
  code: string;
  name: string;
  description?: string;
}

export interface DictionaryTypeModalProps {
  onClose: () => void;
  onCreated: (code: string) => void;
}

const VALID_TYPE_FIELDS = new Set(['code', 'name', 'description']);

export const DictionaryTypeModal: React.FC<DictionaryTypeModalProps> = ({
  onClose,
  onCreated,
}) => {
  const { message } = AntdApp.useApp();
  const { t } = useI18n();
  const qc = useQueryClient();
  const [form] = Form.useForm<DictionaryTypeFormValues>();
  const [isDirty, setIsDirty] = useState(false);

  useDirtyGuard(isDirty);

  const createMutation = useMutation({
    mutationFn: (vals: DictionaryTypeFormValues) => systemApi.createDictionary(vals),
    onSuccess: async (created) => {
      message.success(t('system.dictTypeCreated'));
      setIsDirty(false);
      onCreated(created.code);
      await qc.invalidateQueries({ queryKey: dictionariesKeys.all });
    },
    onError: (err) => {
      applyApiFormError(form, err, {
        validFields: VALID_TYPE_FIELDS,
        fallbackMessage: t('system.dictTypeCreateFailed'),
      });
    },
  });

  return (
    <ModalForm<DictionaryTypeFormValues>
      title={t('system.dictCreateType')}
      open
      form={form}
      width={520}
      onValuesChange={() => setIsDirty(true)}
      modalProps={{
        okText: t('common.create'),
        cancelText: t('common.cancel'),
        onCancel: () => {
          setIsDirty(false);
          onClose();
        },
      }}
      submitter={{ submitButtonProps: { loading: createMutation.isPending } }}
      onFinish={async (vals) => {
        createMutation.mutate(vals);
      }}
    >
      <Form.Item
        label={t('system.dictTypeCode')}
        name="code"
        rules={[{ required: true, message: t('system.dictTypeCodeRequired') }]}
      >
        <Input placeholder={t('system.dictTypeCodePlaceholder')} />
      </Form.Item>
      <Form.Item
        label={t('system.dictTypeName')}
        name="name"
        rules={[{ required: true, message: t('system.dictTypeNameRequired') }]}
      >
        <Input placeholder={t('system.dictTypeNamePlaceholder')} />
      </Form.Item>
      <Form.Item label={t('common.description')} name="description">
        <Input.TextArea rows={2} />
      </Form.Item>
    </ModalForm>
  );
};
