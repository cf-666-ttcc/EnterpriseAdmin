import React, { useState } from 'react';
import { Alert, Form } from 'antd';
import { LoginForm, ProFormText } from '@ant-design/pro-components/form';
import { LockOutlined, UserOutlined } from '@ant-design/icons';
import { useAuth } from '@/app/AuthContext';
import { ApiError } from '@/api/client';
import type { LoginInput } from './types';

export const LoginPage: React.FC = () => {
  const [form] = Form.useForm<LoginInput>();
  const { login } = useAuth();
  const [errorBanner, setErrorBanner] = useState<{ message: string; traceId?: string } | null>(
    null,
  );

  const handleFinish = async (values: LoginInput) => {
    setErrorBanner(null);
    try {
      await login({
        userName: values.userName.trim(),
        password: values.password,
      });
    } catch (err) {
      if (err instanceof ApiError) {
        if (err.fieldErrors) {
          form.setFields(
            Object.entries(err.fieldErrors).map(([field, messages]) => ({
              name: field.charAt(0).toLowerCase() + field.slice(1) as keyof LoginInput,
              errors: messages,
            })),
          );
        }
        if (err.status === 429) {
          const waitText = err.retryAfterSeconds
            ? `请在 ${err.retryAfterSeconds} 秒后重试`
            : '请稍后再试';
          setErrorBanner({
            message: `登录尝试过于频繁，${waitText}`,
            traceId: err.traceId,
          });
        } else {
          setErrorBanner({
            message: err.problem?.detail || err.problem?.title || err.message || '用户名或密码错误',
            traceId: err.traceId,
          });
        }
      } else {
        setErrorBanner({ message: '登录失败，请稍后重试' });
      }
    }
  };

  return (
    <main className="login-page">
      <LoginForm<LoginInput>
        form={form}
        logo="/brand.svg"
        title={<h1>企业后台管理</h1>}
        subTitle="请使用企业账号登录"
        onFinish={handleFinish}
        requiredMark={false}
        contentStyle={{ width: '100%', maxWidth: 344 }}
        submitter={{ searchConfig: { submitText: '登录' } }}
        message={errorBanner && (
          <Alert
            type="error"
            showIcon
            title={errorBanner.message}
            description={errorBanner.traceId ? '追踪编号：' + errorBanner.traceId : undefined}
          />
        )}
      >
        <ProFormText
          name="userName"
          label="用户名"
          placeholder="请输入用户名"
          fieldProps={{ size: 'large', prefix: <UserOutlined />, autoFocus: true, autoComplete: 'username' }}
          rules={[{ required: true, message: '请输入用户名' }]}
        />
        <ProFormText.Password
          name="password"
          label="密码"
          placeholder="请输入密码"
          fieldProps={{ size: 'large', prefix: <LockOutlined />, autoComplete: 'current-password' }}
          rules={[{ required: true, message: '请输入密码' }]}
        />
      </LoginForm>
    </main>
  );
};
