import React, { useEffect, useMemo, useState } from 'react';
import { App as AntdApp, ConfigProvider, theme as antdTheme } from 'antd';
import zhCN from 'antd/locale/zh_CN';
import enUS from 'antd/locale/en_US';
import { QueryClientProvider } from '@tanstack/react-query';
import { BrowserRouter } from 'react-router-dom';
import dayjs from 'dayjs';
import 'dayjs/locale/zh-cn';
import 'dayjs/locale/en';
import { queryClient } from './providers/queryClient';
import { ErrorBoundary } from './pages/ErrorBoundary';
import { AuthProvider } from './providers/AuthProvider';
import { BrandProvider } from './providers/BrandProvider';
import { useSiteBrand } from './providers/BrandContext';
import { AppRoutes } from './router/routes';
import { LayoutSettingsProvider } from './providers/LayoutSettingsProvider';
import { useThemeSettings } from './providers/LayoutSettingsContext';
import { UserPreferencesProvider } from './providers/UserPreferencesProvider';
import { DirtyGuardProvider } from '@/shared/hooks/useDirtyGuard';
import { I18nProvider, type AppLocale } from '@/shared/i18n';

dayjs.locale('zh-cn');

const AppThemeShell: React.FC = () => {
  const { resolvedNavTheme, colorPrimary } = useThemeSettings();
  const brand = useSiteBrand();
  const [locale, setLocale] = useState<AppLocale>('zh-CN');
  const isDark = resolvedNavTheme === 'realDark';
  const antdLocale = locale === 'en-US' ? enUS : zhCN;
  const effectivePrimaryColor = colorPrimary ?? brand.primaryColor;

  useEffect(() => {
    document.documentElement.style.setProperty('--app-primary', effectivePrimaryColor);
  }, [effectivePrimaryColor]);

  const antdThemeConfig = useMemo(
    () => ({
      algorithm: isDark ? antdTheme.darkAlgorithm : antdTheme.defaultAlgorithm,
      token: {
        colorPrimary: effectivePrimaryColor,
        borderRadius: 6,
        ...(isDark ? {} : { colorBgLayout: '#f5f5f5' }),
        fontFamily: 'inherit',
      },
    }),
    [effectivePrimaryColor, isDark],
  );

  return (
    <I18nProvider locale={locale}>
      <ConfigProvider locale={antdLocale} theme={antdThemeConfig}>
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
