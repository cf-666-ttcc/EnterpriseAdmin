import { ModalForm } from '@ant-design/pro-components/form';
import React from 'react';
import { App as AntdApp, Form, Input } from 'antd';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { ApiError } from '@/api/client';
import { useI18n } from '@/shared/i18n';
import { applyApiFormError } from '@/shared/utils/formErrors';
import {
  assetsApi,
  type AssetDetailDto,
  type CreateAssetRequest,
  type UpdateAssetRequest,
} from '../api';
import { assetsKeys } from '../api/queryKeys';

type AssetFormValues = Pick<CreateAssetRequest, 'assetCode' | 'name' | 'category' | 'notes'>;

export interface AssetFormModalProps {
  editing: AssetDetailDto | null;
  onClose: () => void;
}

const VALID_ASSET_FIELDS = new Set(['assetCode', 'name', 'category', 'notes']);

export const AssetFormModal: React.FC<AssetFormModalProps> = ({ editing, onClose }) => {
  const { t } = useI18n();
  const { message } = AntdApp.useApp();
  const queryClient = useQueryClient();
  const [form] = Form.useForm<AssetFormValues>();

  const createMutation = useMutation({
    mutationFn: (payload: CreateAssetRequest) => assetsApi.create(payload),
    onSuccess: () => {
      message.success(t('assets.created'));
      onClose();
      queryClient.invalidateQueries({ queryKey: assetsKeys.all });
    },
    onError: (err: unknown) => {
      applyApiFormError(form, err, {
        validFields: VALID_ASSET_FIELDS,
        fallbackMessage: t('assets.createFail'),
      });
    },
  });

  const updateMutation = useMutation({
    mutationFn: ({ id, payload }: { id: string; payload: UpdateAssetRequest }) =>
      assetsApi.update(id, payload),
    onSuccess: (_asset, variables) => {
      message.success(t('assets.updated'));
      onClose();
      queryClient.invalidateQueries({ queryKey: assetsKeys.all });
      queryClient.invalidateQueries({ queryKey: assetsKeys.detail(variables.id) });
    },
    onError: (err: unknown) => {
      if (err instanceof ApiError && err.code === 'ASSET_VERSION_CONFLICT') {
        void queryClient.invalidateQueries({ queryKey: assetsKeys.all });
      }
      applyApiFormError(form, err, {
        validFields: VALID_ASSET_FIELDS,
        fallbackMessage: t('assets.updateFail'),
      });
    },
  });

  const handleSubmit = async (values: AssetFormValues) => {
    if (editing) {
      updateMutation.mutate({
        id: editing.id,
        payload: {
          name: values.name,
          category: values.category,
          notes: values.notes ?? null,
          rowVersion: editing.rowVersion,
        },
      });
    } else {
      createMutation.mutate({
        assetCode: values.assetCode,
        name: values.name,
        category: values.category,
        departmentId: null,
        notes: values.notes ?? null,
      });
    }
  };

  return (
    <ModalForm<AssetFormValues>
      title={editing ? t('assets.edit') : t('assets.create')}
      open
      form={form}
      width={520}
      initialValues={editing ?? undefined}
      modalProps={{ okText: t('assets.ok'), onCancel: onClose }}
      submitter={{ submitButtonProps: { loading: createMutation.isPending || updateMutation.isPending } }}
      onFinish={handleSubmit}
    >
      <Form.Item
        name="assetCode"
        label={t('assets.code')}
        rules={[{ required: true, message: t('assets.codeRequired') }]}
      >
        <Input disabled={Boolean(editing)} maxLength={50} />
      </Form.Item>
      <Form.Item
        name="name"
        label={t('assets.name')}
        rules={[{ required: true, message: t('assets.nameRequired') }]}
      >
        <Input maxLength={120} />
      </Form.Item>
      <Form.Item
        name="category"
        label={t('assets.categoryLabel')}
        rules={[{ required: true, message: t('assets.categoryRequired') }]}
      >
        <Input maxLength={60} />
      </Form.Item>
      <Form.Item name="notes" label={t('assets.notes')}>
        <Input.TextArea rows={3} maxLength={500} />
      </Form.Item>
    </ModalForm>
  );
};
