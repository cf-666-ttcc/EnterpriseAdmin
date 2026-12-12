import React, { useState } from 'react';
import { Alert, App as AntdApp, Form, Input, Modal } from 'antd';
import { authApi } from '@/api/endpoints';
import { ApiError } from '@/api/client';
import { useAuth } from '@/app/AuthContext';

interface ChangePasswordFormValues {
  currentPassword: string;
  newPassword: string;
  confirmPassword: string;
}

export interface ChangePasswordModalProps {
  open: boolean;
  onClose: () => void;
}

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
        if (err.fieldErrors) {
          form.setFields(
            Object.entries(err.fieldErrors).map(([field, messages]) => ({
              name: (field.charAt(0).toLowerCase() +
                field.slice(1)) as keyof ChangePasswordFormValues,
              errors: messages,
            })),
          );
        }
        setErrorMessage(err.problem?.detail || err.problem?.title || err.message);
      }
    } finally {
      setSubmitting(false);
    }
  };

  return (
    <Modal
      title="修改密码"
      open={open}
      onOk={handleOk}
      onCancel={handleCancel}
      confirmLoading={submitting}
      okText="确认修改"
      cancelText="取消"
      destroyOnClose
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
          rules={[
            { required: true, message: '请输入新密码' },
            { min: 8, message: '新密码长度不能少于 8 位' },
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
