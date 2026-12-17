import React, { useEffect, useState } from 'react';
import { Alert, Form } from 'antd';
import { LoginForm, ProFormText } from '@ant-design/pro-components/form';
import { LockOutlined, UserOutlined } from '@ant-design/icons';
import { useAuth } from '@/app/AuthContext';
import { useSiteBrand } from '@/app/BrandContext';
import { ApiError } from '@/api/client';
import { applyApiFormError } from '@/shared/formErrors';
import { useI18n } from '@/shared/i18n';
import type { LoginInput } from './types';

const LOGIN_FIELDS = new Set<string>(['userName', 'password']);

export const LoginPage: React.FC = () => {
  const [form] = Form.useForm<LoginInput>();
  const { login } = useAuth();
  const brand = useSiteBrand();
  const { t } = useI18n();
  const [errorBanner, setErrorBanner] = useState<{ message: string; traceId?: string } | null>(
    null,
  );

  const siteTitle = brand.siteName || t('shell.defaultSiteName');

  useEffect(() => {
    document.title = `${t('auth.loginSubmit')} - ${siteTitle}`;
  }, [siteTitle, t]);

  const handleFinish = async (values: LoginInput) => {
    setErrorBanner(null);
    try {
      await login({
        userName: values.userName.trim(),
        password: values.password,
      });
    } catch (err) {
      if (err instanceof ApiError && err.status === 429) {
        const wait = err.retryAfterSeconds
          ? t('auth.waitSeconds', { seconds: err.retryAfterSeconds })
          : t('auth.waitLater');
        setErrorBanner({
          message: t('auth.loginRateLimited', { wait }),
          traceId: err.traceId,
        });
      } else {
        const applied = applyApiFormError(form, err, {
          validFields: LOGIN_FIELDS,
          fallbackMessage: t('auth.loginInvalidCredentials'),
          alwaysShowBanner: true,
        });
        if (applied.bannerMessage) {
          setErrorBanner({ message: applied.bannerMessage, traceId: applied.traceId });
        }
      }
    }
  };

  return (
    <main className="login-page" data-testid="login-page">
      <LoginForm<LoginInput>
        form={form}
        logo={brand.logoUrl}
        title={<h1 data-testid="login-brand-title">{siteTitle}</h1>}
        subTitle={t('auth.loginSubtitle')}
        onFinish={handleFinish}
        requiredMark={false}
        contentStyle={{ width: '100%', maxWidth: 344 }}
        submitter={{ searchConfig: { submitText: t('auth.loginSubmit') } }}
        message={errorBanner && (
          <Alert
            type="error"
            showIcon
            title={errorBanner.message}
            description={errorBanner.traceId ? t('errors.traceLabel', { traceId: errorBanner.traceId }) : undefined}
          />
        )}
      >
        <ProFormText
          name="userName"
          label={t('auth.userName')}
          placeholder={t('auth.userNamePlaceholder')}
          fieldProps={{ size: 'large', prefix: <UserOutlined />, autoFocus: true, autoComplete: 'username' }}
          rules={[{ required: true, message: t('auth.userNameRequired') }]}
        />
        <ProFormText.Password
          name="password"
          label={t('auth.password')}
          placeholder={t('auth.passwordPlaceholder')}
          fieldProps={{ size: 'large', prefix: <LockOutlined />, autoComplete: 'current-password' }}
          rules={[{ required: true, message: t('auth.passwordRequired') }]}
        />
      </LoginForm>
    </main>
  );
};
