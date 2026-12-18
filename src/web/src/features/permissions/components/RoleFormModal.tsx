import { ModalForm } from '@ant-design/pro-components/form';
import React, { useMemo } from 'react';
import { App as AntdApp, Form, Input } from 'antd';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { useI18n } from '@/shared/i18n';
import { applyApiFormError } from '@/shared/utils/formErrors';
import { permissionsApi } from '../api';
import { rolesKeys } from '../api/queryKeys';
import type { RoleDto } from '../types';

interface RoleFormValues {
  name: string;
  description?: string;
}

export interface RoleFormModalProps {
  editingRole: RoleDto | null;
  onClose: () => void;
}

const VALID_ROLE_FIELDS = new Set(['name', 'description']);

export const RoleFormModal: React.FC<RoleFormModalProps> = ({ editingRole, onClose }) => {
  const { t } = useI18n();
  const { message } = AntdApp.useApp();
  const qc = useQueryClient();
  const [form] = Form.useForm<RoleFormValues>();

  const initialValues = useMemo<Partial<RoleFormValues> | undefined>(
    () =>
      editingRole
        ? {
            name: editingRole.name,
            description: editingRole.description ?? '',
          }
        : undefined,
    [editingRole],
  );

  const saveMutation = useMutation({
    mutationFn: (values: RoleFormValues) =>
      editingRole
        ? permissionsApi.updateRole(editingRole.id, {
            description: values.description,
            rowVersion: editingRole.rowVersion,
          })
        : permissionsApi.createRole(values),
    onSuccess: async () => {
      message.success(editingRole ? t('permissions.roleUpdated') : t('permissions.roleCreated'));
      onClose();
      await qc.invalidateQueries({ queryKey: rolesKeys.all });
    },
    onError: (err) => {
      applyApiFormError(form, err, {
        validFields: VALID_ROLE_FIELDS,
        fallbackMessage: t('permissions.roleFailed'),
      });
    },
  });

  return (
    <ModalForm<RoleFormValues>
      title={editingRole ? t('permissions.editRole') : t('permissions.newRole')}
      open
      form={form}
      width={520}
      initialValues={initialValues}
      modalProps={{ onCancel: onClose }}
      submitter={{
        searchConfig: { submitText: t('common.save'), resetText: t('common.cancel') },
        submitButtonProps: { loading: saveMutation.isPending },
      }}
      onFinish={async (vals) => {
        saveMutation.mutate(vals);
      }}
    >
      <Form.Item
        label={t('permissions.roleName')}
        name="name"
        rules={[{ required: true, message: t('permissions.requireRole') }]}
      >
        <Input disabled={Boolean(editingRole)} placeholder={t('permissions.roleExample')} />
      </Form.Item>
      <Form.Item label={t('permissions.roleDescription')} name="description">
        <Input.TextArea rows={3} placeholder={t('permissions.roleHint')} />
      </Form.Item>
    </ModalForm>
  );
};
