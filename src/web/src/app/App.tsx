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
import { AppRoutes } from './routes';
import { LayoutSettingsProvider, useLayoutSettings } from './LayoutSettingsContext';
import { UserPreferencesProvider } from './UserPreferencesContext';

dayjs.locale('zh-cn');

const AppThemeShell: React.FC = () => {
  const { settings } = useLayoutSettings();
  const [locale, setLocale] = useState<'zh-CN' | 'en-US'>('zh-CN');
  const isDark = settings.navTheme === 'realDark';
  const antdLocale = locale === 'en-US' ? enUS : zhCN;

  return (
    <ConfigProvider
      locale={antdLocale}
      theme={{
        algorithm: isDark ? antdTheme.darkAlgorithm : antdTheme.defaultAlgorithm,
        token: {
          colorPrimary: settings.colorPrimary,
          borderRadius: 6,
          ...(isDark ? {} : { colorBgLayout: '#f5f5f5' }),
          fontFamily: 'inherit',
        },
      }}
    >
      <AntdApp>
        <ErrorBoundary>
          <QueryClientProvider client={queryClient}>
            <BrowserRouter>
              <AuthProvider>
                <UserPreferencesProvider onLocaleChange={setLocale}>
                  <AppRoutes />
                </UserPreferencesProvider>
              </AuthProvider>
            </BrowserRouter>
          </QueryClientProvider>
        </ErrorBoundary>
      </AntdApp>
    </ConfigProvider>
  );
};

export const App: React.FC = () => {
  return (
    <LayoutSettingsProvider>
      <AppThemeShell />
    </LayoutSettingsProvider>
  );
};
