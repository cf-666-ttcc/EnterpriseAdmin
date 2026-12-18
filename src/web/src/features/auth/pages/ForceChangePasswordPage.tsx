import React, { useEffect, useState } from 'react';
import { Alert, App as AntdApp, Button, Card, Form, Input, Space, Typography } from 'antd';
import { LockOutlined, LogoutOutlined } from '@ant-design/icons';
import { useNavigate } from 'react-router-dom';
import { authApi } from '../api';
import { ApiError } from '@/api/client';
import { useAuth } from '@/app/providers/AuthContext';
import { useSiteBrand } from '@/app/providers/BrandContext';
import { applyApiFormError } from '@/shared/utils/formErrors';
import { validatePasswordComplexity } from '@/shared/utils/format';
import { useI18n } from '@/shared/i18n';

interface ForceChangeFormValues {
  currentPassword: string;
  newPassword: string;
  confirmPassword: string;
}

const VALID_FIELD_NAMES = new Set<keyof ForceChangeFormValues>([
  'currentPassword',
  'newPassword',
  'confirmPassword',
]);

export const ForceChangePasswordPage: React.FC = () => {
  const [form] = Form.useForm<ForceChangeFormValues>();
  const { message } = AntdApp.useApp();
  const { user, logout, refreshUser } = useAuth();
  const brand = useSiteBrand();
  const navigate = useNavigate();
  const { t } = useI18n();
  const [submitting, setSubmitting] = useState(false);
  const [errorBanner, setErrorBanner] = useState<string | null>(null);

  const siteTitle = brand.siteName || t('shell.defaultSiteName');

  useEffect(() => {
    document.title = `${t('auth.forceChangePasswordTitle')} - ${siteTitle}`;
  }, [siteTitle, t]);

  const handleFinish = async (values: ForceChangeFormValues) => {
    setErrorBanner(null);
    setSubmitting(true);
    try {
      await authApi.changePassword({
        currentPassword: values.currentPassword,
        newPassword: values.newPassword,
      });
      message.success(t('auth.forceChangePasswordSuccess'));
      const refreshed = await refreshUser();
      if (refreshed && !refreshed.mustChangePassword) {
        navigate('/', { replace: true });
      }
    } catch (err) {
      if (!(err instanceof ApiError)) throw err;
      const applied = applyApiFormError(form, err, {
        validFields: VALID_FIELD_NAMES,
        fieldAlias: { password: 'newPassword' },
      });
      setErrorBanner(applied.bannerMessage);
    } finally {
      setSubmitting(false);
    }
  };

  return (
    <main
      data-testid="force-change-password-page"
      style={{
        minHeight: '100vh',
        display: 'flex',
        flexDirection: 'column',
        alignItems: 'center',
        justifyContent: 'center',
        padding: 24,
        background: 'var(--ant-color-bg-layout, #f5f5f5)',
        position: 'relative',
      }}
    >
      <div style={{ position: 'absolute', top: 20, right: 24 }}>
        <Button icon={<LogoutOutlined />} onClick={() => void logout()}>
          {t('auth.logoutAction')}
        </Button>
      </div>
      <Card style={{ width: '100%', maxWidth: 440 }}>
        <Space orientation="vertical" size={16} style={{ width: '100%' }}>
          <div>
            <Typography.Title level={3} style={{ marginTop: 0, marginBottom: 4 }}>
              {t('auth.forceChangePasswordTitle')}
            </Typography.Title>
            <Typography.Text type="secondary">
              {user ? `${user.displayName} (${user.userName}) · ` : ''}
              {t('auth.forceChangePasswordSubtitle')}
            </Typography.Text>
          </div>
          <Alert type="info" showIcon title={t('auth.forceChangePasswordNotice')} />
          {errorBanner && <Alert type="error" showIcon title={errorBanner} />}
          <Form<ForceChangeFormValues>
            form={form}
            layout="vertical"
            autoComplete="off"
            onFinish={(vals) => void handleFinish(vals)}
          >
            <Form.Item
              label={t('auth.currentPassword')}
              name="currentPassword"
              rules={[{ required: true, message: t('auth.currentPasswordRequired') }]}
            >
              <Input.Password
                prefix={<LockOutlined />}
                autoComplete="current-password"
                placeholder={t('auth.currentPasswordRequired')}
              />
            </Form.Item>
            <Form.Item
              label={t('auth.newPassword')}
              name="newPassword"
              extra={t('auth.newPasswordExtra')}
              dependencies={['currentPassword']}
              rules={[
                { required: true, message: t('auth.newPasswordRequired') },
                { validator: (_, value: string | undefined) => validatePasswordComplexity(value) },
                ({ getFieldValue }) => ({
                  validator(_, value: string | undefined) {
                    if (!value || value !== getFieldValue('currentPassword')) {
                      return Promise.resolve();
                    }
                    return Promise.reject(new Error(t('errors.PASSWORD_SAME_AS_CURRENT')));
                  },
                }),
              ]}
            >
              <Input.Password
                prefix={<LockOutlined />}
                autoComplete="new-password"
                placeholder={t('auth.newPasswordRequired')}
              />
            </Form.Item>
            <Form.Item
              label={t('auth.confirmPassword')}
              name="confirmPassword"
              dependencies={['newPassword']}
              rules={[
                { required: true, message: t('auth.confirmPasswordRequired') },
                ({ getFieldValue }) => ({
                  validator(_, value: string | undefined) {
                    if (!value || getFieldValue('newPassword') === value) {
                      return Promise.resolve();
                    }
                    return Promise.reject(new Error(t('auth.confirmPasswordMismatch')));
                  },
                }),
              ]}
            >
              <Input.Password
                prefix={<LockOutlined />}
                autoComplete="new-password"
                placeholder={t('auth.confirmPasswordRequired')}
              />
            </Form.Item>
            <Form.Item style={{ marginBottom: 0 }}>
              <Button type="primary" htmlType="submit" block loading={submitting}>
                {t('auth.changePasswordConfirm')}
              </Button>
            </Form.Item>
          </Form>
        </Space>
      </Card>
    </main>
  );
};
