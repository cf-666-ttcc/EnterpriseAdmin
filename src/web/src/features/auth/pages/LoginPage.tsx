import React, { useEffect } from 'react';
import { App as AntdApp, Form } from 'antd';
import { LoginForm, ProFormText } from '@ant-design/pro-components/form';
import { LockOutlined, UserOutlined } from '@ant-design/icons';
import { useAuth } from '@/app/providers/AuthContext';
import { useSiteBrand } from '@/app/providers/BrandContext';
import { ApiError } from '@/api/client';
import { applyApiFormError } from '@/shared/utils/formErrors';
import { useI18n } from '@/shared/i18n';
import type { LoginInput } from '../types';

const LOGIN_FIELDS = new Set<string>(['userName', 'password']);

export const LoginPage: React.FC = () => {
  const [form] = Form.useForm<LoginInput>();
  const { login } = useAuth();
  const { message } = AntdApp.useApp();
  const brand = useSiteBrand();
  const { t } = useI18n();

  const siteTitle = brand.siteName || t('shell.defaultSiteName');

  useEffect(() => {
    document.title = `${t('auth.loginSubmit')} - ${siteTitle}`;
  }, [siteTitle, t]);

  const handleFinish = async (values: LoginInput) => {
    try {
      await login({
        userName: values.userName.trim(),
        password: values.password,
      });
    } catch (err) {
      applyApiFormError(form, err, {
        validFields: LOGIN_FIELDS,
        fallbackMessage: t('auth.loginInvalidCredentials'),
      });
      if (err instanceof ApiError && !err.globalHandled) {
        message.error({
          key: 'login-error',
          content: err.localizedMessage || t('auth.loginInvalidCredentials'),
        });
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
