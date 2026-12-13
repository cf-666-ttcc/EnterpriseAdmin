import React, { useState } from 'react';
import { Alert, Button, Card, Form, Input, Typography } from 'antd';
import { LockOutlined, UserOutlined } from '@ant-design/icons';
import { useLocation, useNavigate } from 'react-router-dom';
import { useAuth } from '@/app/AuthContext';
import { ApiError } from '@/api/client';
import type { LoginInput } from '@/api/types';

export const LoginPage: React.FC = () => {
  const [form] = Form.useForm<LoginInput>();
  const { login } = useAuth();
  const navigate = useNavigate();
  const location = useLocation();
  const [submitting, setSubmitting] = useState(false);
  const [errorBanner, setErrorBanner] = useState<{ message: string; traceId?: string } | null>(
    null,
  );

  const rawFrom = (location.state as { from?: unknown } | null)?.from;
  const from =
    typeof rawFrom === 'string' &&
    rawFrom.startsWith('/') &&
    !rawFrom.startsWith('//') &&
    rawFrom !== '/login'
      ? rawFrom
      : '/';

  const handleFinish = async (values: LoginInput) => {
    setSubmitting(true);
    setErrorBanner(null);
    try {
      await login({
        userName: values.userName.trim(),
        password: values.password,
      });
      navigate(from, { replace: true });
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
    } finally {
      setSubmitting(false);
    }
  };

  return (
    <div
      style={{
        minHeight: '100vh',
        display: 'flex',
        justifyContent: 'center',
        alignItems: 'center',
        padding: 16,
        background: 'linear-gradient(135deg, #f0f5ff 0%, #e6f4ff 100%)',
      }}
    >
      <Card style={{ width: '100%', maxWidth: 420, boxShadow: '0 4px 20px rgba(0,0,0,0.08)' }}>
        <div style={{ textAlign: 'center', marginBottom: 24 }}>
          <Typography.Title level={3} style={{ marginBottom: 4 }}>
            企业级后台管理系统
          </Typography.Title>
          <Typography.Text type="secondary">请使用企业账号登录</Typography.Text>
        </div>

        {errorBanner && (
          <Alert
            type="error"
            showIcon
            style={{ marginBottom: 16 }}
            message={errorBanner.message}
            description={errorBanner.traceId ? `追踪编号：${errorBanner.traceId}` : undefined}
          />
        )}

        <Form<LoginInput>
          form={form}
          layout="vertical"
          onFinish={handleFinish}
          autoComplete="off"
          requiredMark={false}
        >
          <Form.Item
            label="用户名"
            name="userName"
            rules={[{ required: true, message: '请输入用户名' }]}
          >
            <Input
              prefix={<UserOutlined />}
              placeholder="请输入用户名"
              size="large"
              autoFocus
              autoComplete="username"
            />
          </Form.Item>

          <Form.Item
            label="密码"
            name="password"
            rules={[{ required: true, message: '请输入密码' }]}
          >
            <Input.Password
              prefix={<LockOutlined />}
              placeholder="请输入密码"
              size="large"
              autoComplete="current-password"
            />
          </Form.Item>

          <Form.Item style={{ marginBottom: 0, marginTop: 24 }}>
            <Button type="primary" htmlType="submit" size="large" block loading={submitting}>
              登录
            </Button>
          </Form.Item>
        </Form>
      </Card>
    </div>
  );
};
