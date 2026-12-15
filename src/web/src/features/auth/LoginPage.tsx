import React, { useState } from 'react';
import { Alert, Form } from 'antd';
import { LoginForm, ProFormText } from '@ant-design/pro-components/form';
import { LockOutlined, UserOutlined } from '@ant-design/icons';
import { useAuth } from '@/app/AuthContext';
import { ApiError } from '@/api/client';
import { applyApiFormError } from '@/shared/formErrors';
import type { LoginInput } from './types';

const LOGIN_FIELDS = new Set<string>(['userName', 'password']);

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
      if (err instanceof ApiError && err.status === 429) {
        const waitText = err.retryAfterSeconds
          ? `请在 ${err.retryAfterSeconds} 秒后重试`
          : '请稍后再试';
        setErrorBanner({
          message: `登录尝试过于频繁，${waitText}`,
          traceId: err.traceId,
        });
      } else {
        const applied = applyApiFormError(form, err, {
          validFields: LOGIN_FIELDS,
          fallbackMessage: '用户名或密码错误',
          alwaysShowBanner: true,
        });
        if (applied.bannerMessage) {
          setErrorBanner({ message: applied.bannerMessage, traceId: applied.traceId });
        }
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
