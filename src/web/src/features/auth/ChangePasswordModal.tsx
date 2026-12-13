import React, { useState } from 'react';
import { Alert, App as AntdApp, Form, Input, Modal } from 'antd';
import { authApi } from '@/api/endpoints';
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
  const [submitting, setSubmitting] = useState(false);
  const [errorMessage, setErrorMessage] = useState<string | null>(null);
  const { message } = AntdApp.useApp();
  const { logout } = useAuth();

  const handleCancel = () => {
    form.resetFields();
    setErrorMessage(null);
    onClose();
  };

  const handleOk = async () => {
    try {
      const values = await form.validateFields();
      setSubmitting(true);
      setErrorMessage(null);
      await authApi.changePassword({
        currentPassword: values.currentPassword,
        newPassword: values.newPassword,
      });
      message.success('密码修改成功，请使用新密码重新登录');
      handleCancel();
      await logout();
    } catch (err) {
      if (err instanceof ApiError) {
        const extraErrors: string[] = [];
        if (err.fieldErrors) {
          const mappedFields: { name: keyof ChangePasswordFormValues; errors: string[] }[] = [];
          for (const [rawField, messages] of Object.entries(err.fieldErrors)) {
            const camel = rawField.charAt(0).toLowerCase() + rawField.slice(1);
            // Backend ASP.NET Identity returns aggregate password errors under key "password"
            const targetName = (camel === 'password' ? 'newPassword' : camel) as keyof ChangePasswordFormValues;
            if (VALID_FIELD_NAMES.has(targetName)) {
              mappedFields.push({ name: targetName, errors: messages });
            } else {
              extraErrors.push(...messages);
            }
          }
          if (mappedFields.length > 0) {
            form.setFields(mappedFields);
          }
        }
        const detail = extraErrors.join('；') || err.problem?.detail || err.problem?.title || err.message;
        setErrorMessage(detail);
      }
    } finally {
      setSubmitting(false);
    }
  };

  return (
    <Modal
      title="修改密码"
      open={open}
      onOk={() => void handleOk()}
      onCancel={handleCancel}
      confirmLoading={submitting}
      okText="确认修改"
      cancelText="取消"
      destroyOnHidden
    >
      {errorMessage && (
        <Alert type="error" showIcon message={errorMessage} style={{ marginBottom: 16 }} />
      )}
      <Form<ChangePasswordFormValues> form={form} layout="vertical" autoComplete="off">
        <Form.Item
          label="当前密码"
          name="currentPassword"
          rules={[{ required: true, message: '请输入当前密码' }]}
        >
          <Input.Password autoComplete="current-password" />
        </Form.Item>
        <Form.Item
          label="新密码"
          name="newPassword"
          extra="至少 8 位，需同时包含大写字母、小写字母与数字"
          rules={[
            { required: true, message: '请输入新密码' },
            { validator: (_, value: string | undefined) => validatePasswordComplexity(value) },
          ]}
        >
          <Input.Password autoComplete="new-password" />
        </Form.Item>
        <Form.Item
          label="确认新密码"
          name="confirmPassword"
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
        >
          <Input.Password autoComplete="new-password" />
        </Form.Item>
      </Form>
    </Modal>
  );
};
