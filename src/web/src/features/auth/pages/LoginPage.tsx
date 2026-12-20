import React, { useEffect, useRef, useState } from 'react';
import { App as AntdApp, Button, Checkbox, Form, Input } from 'antd';
import { ArrowRightOutlined, GlobalOutlined, LockOutlined, UserOutlined } from '@ant-design/icons';
import { useAuth } from '@/app/providers/AuthContext';
import { useSiteBrand } from '@/app/providers/BrandContext';
import { useUserPreferences } from '@/app/providers/UserPreferencesContext';
import { ApiError } from '@/api/client';
import { applyApiFormError } from '@/shared/utils/formErrors';
import { useI18n, type AppLocale } from '@/shared/i18n';
import { LoginDotGridBackground } from '../components/LoginDotGridBackground';
import type { LoginInput } from '../types';

const LOGIN_FIELDS = new Set<string>(['userName', 'password']);

const LOCALE_OPTIONS: ReadonlyArray<{
  value: AppLocale;
  labelKey: string;
  titleKey: string;
}> = [
  { value: 'zh-CN', labelKey: 'auth.localeShortZh', titleKey: 'common.localeZhCN' },
  { value: 'en-US', labelKey: 'auth.localeShortEn', titleKey: 'common.localeEnUS' },
];

export const LoginPage: React.FC = () => {
  const [form] = Form.useForm<LoginInput>();
  const [submitting, setSubmitting] = useState(false);
  const [capsLockOn, setCapsLockOn] = useState(false);
  const cardRef = useRef<HTMLElement | null>(null);
  const { login } = useAuth();
  const { message } = AntdApp.useApp();
  const brand = useSiteBrand();
  const { switchLocale } = useUserPreferences();
  const { locale, t } = useI18n();

  const siteTitle = brand.siteName || t('shell.defaultSiteName');

  useEffect(() => {
    document.title = `${t('auth.loginSubmit')} - ${siteTitle}`;
  }, [siteTitle, t]);

  const handleCardPointerMove = (event: React.PointerEvent<HTMLElement>) => {
    const card = cardRef.current;
    if (!card) return;
    const rect = card.getBoundingClientRect();
    card.style.setProperty('--spotlight-x', `${Math.round(event.clientX - rect.left)}px`);
    card.style.setProperty('--spotlight-y', `${Math.round(event.clientY - rect.top)}px`);
    card.style.setProperty('--spotlight-opacity', '1');
  };

  const handleCardPointerLeave = () => {
    cardRef.current?.style.setProperty('--spotlight-opacity', '0');
  };

  const handlePasswordKeyEvent = (event: React.KeyboardEvent<HTMLInputElement>) => {
    if (typeof event.getModifierState === 'function') {
      setCapsLockOn(event.getModifierState('CapsLock'));
    }
  };

  const handleFinish = async (values: LoginInput) => {
    setSubmitting(true);
    try {
      await login({
        userName: values.userName.trim(),
        password: values.password,
        rememberMe: Boolean(values.rememberMe),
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
    } finally {
      setSubmitting(false);
    }
  };

  return (
    <main className="login-page" data-testid="login-page">
      <div className="login-backdrop" aria-hidden="true">
        <div className="login-ambient-orb login-ambient-orb-primary" />
        <div className="login-ambient-orb login-ambient-orb-secondary" />
        <LoginDotGridBackground primaryColor={brand.primaryColor} />
      </div>

      <div className="login-topbar">
        <div
          className="login-locale-switch"
          role="group"
          aria-label={t('shell.localeSwitchLabel')}
        >
          <GlobalOutlined className="login-locale-icon" aria-hidden="true" />
          {LOCALE_OPTIONS.map((option) => {
            const active = locale === option.value;
            return (
              <button
                key={option.value}
                type="button"
                className={`login-locale-option${active ? ' is-active' : ''}`}
                title={t(option.titleKey)}
                aria-pressed={active}
                onClick={() => {
                  if (!active) {
                    void switchLocale(option.value);
                  }
                }}
              >
                {t(option.labelKey)}
              </button>
            );
          })}
        </div>
      </div>

      <div className="login-shell">
        <section
          ref={cardRef}
          className="login-card"
          aria-labelledby="login-brand-title"
          onPointerMove={handleCardPointerMove}
          onPointerLeave={handleCardPointerLeave}
        >
          <div className="login-card-spotlight" aria-hidden="true" />

          <header className="login-header login-stagger login-stagger-1">
            {brand.logoUrl && (
              <div className="login-logo-ring">
                <div className="login-logo-badge">
                  <img src={brand.logoUrl} alt="" />
                </div>
              </div>
            )}
            <h1 id="login-brand-title" data-testid="login-brand-title" className="login-title">
              {siteTitle}
            </h1>
            <p className="login-subtitle">{t('auth.loginSubtitle')}</p>
          </header>

          <div className="login-divider login-stagger login-stagger-2" aria-hidden="true" />

          <Form<LoginInput>
            form={form}
            layout="vertical"
            requiredMark={false}
            initialValues={{ rememberMe: false }}
            onFinish={handleFinish}
            className="login-form"
          >
            <Form.Item
              name="userName"
              label={t('auth.userName')}
              className="login-stagger login-stagger-2"
              rules={[{ required: true, whitespace: true, message: t('auth.userNameRequired') }]}
            >
              <Input
                size="large"
                prefix={
                  <span className="login-input-icon" aria-hidden="true">
                    <UserOutlined />
                  </span>
                }
                placeholder={t('auth.userNamePlaceholder')}
                autoFocus
                autoComplete="username"
                allowClear
              />
            </Form.Item>

            <Form.Item
              name="password"
              label={
                <span className="login-password-label-row">
                  <span>{t('auth.password')}</span>
                  {capsLockOn && (
                    <span className="login-capslock-badge" role="status">
                      {t('auth.capsLockOn')}
                    </span>
                  )}
                </span>
              }
              className="login-stagger login-stagger-3"
              rules={[{ required: true, message: t('auth.passwordRequired') }]}
            >
              <Input.Password
                size="large"
                prefix={
                  <span className="login-input-icon" aria-hidden="true">
                    <LockOutlined />
                  </span>
                }
                placeholder={t('auth.passwordPlaceholder')}
                autoComplete="current-password"
                onKeyDown={handlePasswordKeyEvent}
                onKeyUp={handlePasswordKeyEvent}
                onBlur={() => setCapsLockOn(false)}
              />
            </Form.Item>

            <Form.Item
              name="rememberMe"
              valuePropName="checked"
              className="login-remember-item login-stagger login-stagger-4"
            >
              <Checkbox>{t('auth.rememberMe')}</Checkbox>
            </Form.Item>

            <Form.Item className="login-submit-item login-stagger login-stagger-5">
              <Button
                type="primary"
                htmlType="submit"
                size="large"
                block
                loading={submitting}
                className="login-submit-btn"
              >
                <span className="login-submit-content">
                  <span>{t('auth.loginSubmit')}</span>
                  {!submitting && (
                    <ArrowRightOutlined className="login-submit-arrow" aria-hidden="true" />
                  )}
                </span>
              </Button>
            </Form.Item>
          </Form>
        </section>

        <footer className="login-footer">
          © {new Date().getFullYear()} {siteTitle}
        </footer>
      </div>
    </main>
  );
};
