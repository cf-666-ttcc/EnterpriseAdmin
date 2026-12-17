import { ModalForm, ProFormText } from '@ant-design/pro-components/form';
import React, { useState } from 'react';
import { Alert, App as AntdApp, Form } from 'antd';
import { authApi } from './api';
import { ApiError } from '@/api/client';
import { useAuth } from '@/app/AuthContext';
import { applyApiFormError } from '@/shared/formErrors';
import { validatePasswordComplexity } from '@/shared/format';
import { useI18n } from '@/shared/i18n';

interface ChangePasswordFormValues {
  currentPassword: string;
  newPassword: string;
  confirmPassword: string;
}

export interface ChangePasswordModalProps {
  open: boolean;
  onClose: () => void;
}

const VALID_FIELD_NAMES = new Set<keyof ChangePasswordFormValues>([
  'currentPassword',
  'newPassword',
  'confirmPassword',
]);

export const ChangePasswordModal: React.FC<ChangePasswordModalProps> = ({ open, onClose }) => {
  const [form] = Form.useForm<ChangePasswordFormValues>();
  const [errorMessage, setErrorMessage] = useState<string | null>(null);
  const { message } = AntdApp.useApp();
  const { logout } = useAuth();
  const { t } = useI18n();

  const handleCancel = () => {
    form.resetFields();
    setErrorMessage(null);
    onClose();
  };

  const handleSubmit = async (values: ChangePasswordFormValues) => {
    setErrorMessage(null);
    try {
      await authApi.changePassword({
        currentPassword: values.currentPassword,
        newPassword: values.newPassword,
      });
    } catch (err) {
      if (!(err instanceof ApiError)) throw err;
      const applied = applyApiFormError(form, err, {
        validFields: VALID_FIELD_NAMES,
        // ASP.NET Identity returns aggregate password errors under "password".
        fieldAlias: { password: 'newPassword' },
        alwaysShowBanner: true,
      });
      setErrorMessage(applied.bannerMessage);
      return false;
    }
    message.success(t('auth.changePasswordSuccess'));
    handleCancel();
    await logout();
  };

  return (
    <ModalForm<ChangePasswordFormValues>
      title={t('auth.changePasswordTitle')}
      open={open}
      form={form}
      width={480}
      autoComplete="off"
      modalProps={{
        okText: t('auth.changePasswordConfirm'),
        cancelText: t('common.cancel'),
        onCancel: handleCancel,
        destroyOnHidden: true,
      }}
      onFinish={handleSubmit}
    >
      {errorMessage && (
        <Alert type="error" showIcon title={errorMessage} style={{ marginBottom: 16 }} />
      )}
      <ProFormText.Password
        label={t('auth.currentPassword')}
        name="currentPassword"
        fieldProps={{ autoComplete: 'current-password' }}
        rules={[{ required: true, message: t('auth.currentPasswordRequired') }]}
      />
      <ProFormText.Password
        label={t('auth.newPassword')}
        name="newPassword"
        fieldProps={{ autoComplete: 'new-password' }}
        extra={t('auth.newPasswordExtra')}
        rules={[
          { required: true, message: t('auth.newPasswordRequired') },
          { validator: (_, value: string | undefined) => validatePasswordComplexity(value) },
        ]}
      />
      <ProFormText.Password
        label={t('auth.confirmPassword')}
        name="confirmPassword"
        fieldProps={{ autoComplete: 'new-password' }}
        dependencies={['newPassword']}
        rules={[
          { required: true, message: t('auth.confirmPasswordRequired') },
          ({ getFieldValue }) => ({
            validator(_, value) {
              if (!value || getFieldValue('newPassword') === value) {
                return Promise.resolve();
              }
              return Promise.reject(new Error(t('auth.confirmPasswordMismatch')));
            },
          }),
        ]}
      />
    </ModalForm>
  );
};
