import React, { useState } from 'react';
import { App as AntdApp, ConfigProvider, theme as antdTheme } from 'antd';
import zhCN from 'antd/locale/zh_CN';
import enUS from 'antd/locale/en_US';
import { QueryClientProvider } from '@tanstack/react-query';
import { BrowserRouter } from 'react-router-dom';
import dayjs from 'dayjs';
import 'dayjs/locale/zh-cn';
import 'dayjs/locale/en';
import { queryClient } from './queryClient';
import { ErrorBoundary } from './ErrorBoundary';
import { AuthProvider } from './AuthContext';
import { BrandProvider, useSiteBrand } from './BrandContext';
import { AppRoutes } from './routes';
import { LayoutSettingsProvider, useLayoutSettings } from './LayoutSettingsContext';
import { UserPreferencesProvider } from './UserPreferencesContext';
import { DirtyGuardProvider } from '@/shared/hooks/useDirtyGuard';
import { I18nProvider, type AppLocale } from '@/shared/i18n';

dayjs.locale('zh-cn');

const AppThemeShell: React.FC = () => {
  const { settings, resolvedNavTheme } = useLayoutSettings();
  const brand = useSiteBrand();
  const [locale, setLocale] = useState<AppLocale>('zh-CN');
  const isDark = resolvedNavTheme === 'realDark';
  const antdLocale = locale === 'en-US' ? enUS : zhCN;
  const effectivePrimaryColor = settings.colorPrimary ?? brand.primaryColor;

  return (
    <I18nProvider locale={locale}>
      <ConfigProvider
        locale={antdLocale}
        theme={{
          algorithm: isDark ? antdTheme.darkAlgorithm : antdTheme.defaultAlgorithm,
          token: {
            colorPrimary: effectivePrimaryColor,
            borderRadius: 6,
            ...(isDark ? {} : { colorBgLayout: '#f5f5f5' }),
            fontFamily: 'inherit',
          },
        }}
      >
        <AntdApp>
          <ErrorBoundary>
            <BrowserRouter>
              <DirtyGuardProvider>
                <AuthProvider>
                  <UserPreferencesProvider onLocaleChange={setLocale}>
                    <AppRoutes />
                  </UserPreferencesProvider>
                </AuthProvider>
              </DirtyGuardProvider>
            </BrowserRouter>
          </ErrorBoundary>
        </AntdApp>
      </ConfigProvider>
    </I18nProvider>
  );
};

export const App: React.FC = () => {
  return (
    <QueryClientProvider client={queryClient}>
      <BrandProvider>
        <LayoutSettingsProvider>
          <AppThemeShell />
        </LayoutSettingsProvider>
      </BrandProvider>
    </QueryClientProvider>
  );
};
