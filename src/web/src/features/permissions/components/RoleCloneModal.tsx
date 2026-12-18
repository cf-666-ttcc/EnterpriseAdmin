import { ModalForm } from '@ant-design/pro-components/form';
import React, { useMemo } from 'react';
import { App as AntdApp, Checkbox, Form, Input } from 'antd';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { useI18n } from '@/shared/i18n';
import { applyApiFormError } from '@/shared/utils/formErrors';
import { permissionsApi } from '../api';
import { rolesKeys } from '../api/queryKeys';
import type { RoleDto } from '../types';

interface CloneRoleFormValues {
  name: string;
  description?: string;
  includeMenus: boolean;
}

export interface RoleCloneModalProps {
  sourceRole: RoleDto;
  onClose: () => void;
}

const VALID_CLONE_FIELDS = new Set(['name', 'description', 'includeMenus']);

export const RoleCloneModal: React.FC<RoleCloneModalProps> = ({ sourceRole, onClose }) => {
  const { t } = useI18n();
  const { message } = AntdApp.useApp();
  const qc = useQueryClient();
  const [form] = Form.useForm<CloneRoleFormValues>();

  const initialValues = useMemo<CloneRoleFormValues>(
    () => ({
      name: `${sourceRole.name}_Copy`,
      description: sourceRole.description ?? '',
      includeMenus: true,
    }),
    [sourceRole],
  );

  const cloneMutation = useMutation({
    mutationFn: (values: CloneRoleFormValues) =>
      permissionsApi.cloneRole(sourceRole.id, {
        name: values.name,
        description: values.description,
        includeMenus: values.includeMenus,
      }),
    onSuccess: async () => {
      message.success(t('permissions.cloneSuccess'));
      onClose();
      await qc.invalidateQueries({ queryKey: rolesKeys.all });
    },
    onError: (err) => {
      applyApiFormError(form, err, {
        validFields: VALID_CLONE_FIELDS,
        fallbackMessage: t('permissions.cloneFailed'),
      });
    },
  });

  return (
    <ModalForm<CloneRoleFormValues>
      title={t('permissions.cloneTitle', { name: sourceRole.name })}
      open
      form={form}
      width={520}
      initialValues={initialValues}
      modalProps={{ onCancel: onClose }}
      submitter={{
        searchConfig: { submitText: t('common.confirm'), resetText: t('common.cancel') },
        submitButtonProps: { loading: cloneMutation.isPending },
      }}
      onFinish={async (vals) => {
        cloneMutation.mutate(vals);
      }}
    >
      <Form.Item
        label={t('permissions.roleName')}
        name="name"
        rules={[{ required: true, message: t('permissions.requireRole') }]}
      >
        <Input maxLength={64} placeholder={t('permissions.roleExample')} />
      </Form.Item>
      <Form.Item label={t('permissions.roleDescription')} name="description">
        <Input.TextArea rows={3} maxLength={300} placeholder={t('permissions.roleHint')} />
      </Form.Item>
      <Form.Item name="includeMenus" valuePropName="checked">
        <Checkbox>{t('permissions.cloneIncludeMenus')}</Checkbox>
      </Form.Item>
    </ModalForm>
  );
};
