import { ModalForm, ProFormText } from '@ant-design/pro-components/form';
import React, { useState } from 'react';
import { Alert, App as AntdApp, Form } from 'antd';
import { authApi } from './api';
import { ApiError } from '@/api/client';
import { useAuth } from '@/app/AuthContext';
import { validatePasswordComplexity } from '@/shared/format';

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
      const extraErrors: string[] = [];
      const mappedFields: { name: keyof ChangePasswordFormValues; errors: string[] }[] = [];
      for (const [rawField, messages] of Object.entries(err.fieldErrors ?? {})) {
        const camel = rawField.charAt(0).toLowerCase() + rawField.slice(1);
        // ASP.NET Identity returns aggregate password errors under "password".
        const name = (camel === 'password' ? 'newPassword' : camel) as keyof ChangePasswordFormValues;
        if (VALID_FIELD_NAMES.has(name)) {
          mappedFields.push({ name, errors: messages });
        } else {
          extraErrors.push(...messages);
        }
      }
      form.setFields(mappedFields);
      setErrorMessage(extraErrors.join('；') || err.problem?.detail || err.problem?.title || err.message);
      return false;
    }
    message.success('密码修改成功，请使用新密码重新登录');
    handleCancel();
    await logout();
  };

  return (
    <ModalForm<ChangePasswordFormValues>
      title="修改密码"
      open={open}
      form={form}
      width={480}
      autoComplete="off"
      modalProps={{ okText: '确认修改', onCancel: handleCancel, destroyOnHidden: true }}
      onFinish={handleSubmit}
    >
      {errorMessage && (
        <Alert type="error" showIcon title={errorMessage} style={{ marginBottom: 16 }} />
      )}
      <ProFormText.Password
        label="当前密码"
        name="currentPassword"
        fieldProps={{ autoComplete: 'current-password' }}
        rules={[{ required: true, message: '请输入当前密码' }]}
      />
      <ProFormText.Password
        label="新密码"
        name="newPassword"
        fieldProps={{ autoComplete: 'new-password' }}
        extra="至少 8 位，需同时包含大写字母、小写字母与数字"
        rules={[
          { required: true, message: '请输入新密码' },
          { validator: (_, value: string | undefined) => validatePasswordComplexity(value) },
        ]}
      />
      <ProFormText.Password
        label="确认新密码"
        name="confirmPassword"
        fieldProps={{ autoComplete: 'new-password' }}
        dependencies={['newPassword']}
        rules={[
          { required: true, message: '请再次输入新密码' },
          ({ getFieldValue }) => ({
            validator(_, value) {
              if (!value || getFieldValue('newPassword') === value) {
                return Promise.resolve();
              }
              return Promise.reject(new Error('两次输入的新密码不一致'));
            },
          }),
        ]}
      />
    </ModalForm>
  );
};
