import { App as AntdApp } from 'antd';
import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { LoginPage } from '@/features/auth/pages/LoginPage';
import { I18nProvider, type AppLocale } from '@/shared/i18n';

const mockLogin = vi.fn();
const mockSwitchLocale = vi.fn();

vi.mock('@/app/providers/AuthContext', () => ({
  useAuth: () => ({
    login: mockLogin,
  }),
}));

vi.mock('@/app/providers/BrandContext', () => ({
  useSiteBrand: () => ({
    siteName: 'Enterprise Admin',
    primaryColor: '#1677ff',
    logoUrl: '/brand.svg',
    hasCustomLogo: false,
    defaultLocale: 'zh-CN',
    defaultTimezone: 'Asia/Shanghai',
    defaultDateFormat: 'YYYY-MM-DD',
    isLoaded: true,
    isError: false,
    refreshBrand: vi.fn(),
  }),
}));

vi.mock('@/app/providers/UserPreferencesContext', () => ({
  useUserPreferences: () => ({
    switchLocale: mockSwitchLocale,
  }),
}));

function renderLoginPage(locale: AppLocale = 'zh-CN') {
  return render(
    <I18nProvider locale={locale}>
      <AntdApp>
        <LoginPage />
      </AntdApp>
    </I18nProvider>,
  );
}

describe('LoginPage', () => {
  beforeEach(() => {
    mockLogin.mockReset();
    mockSwitchLocale.mockReset();
  });

  it('renders brand header, animated canvas backdrop, form fields, and locale switcher', () => {
    const { container } = renderLoginPage('zh-CN');

    expect(screen.getByTestId('login-page')).toBeInTheDocument();
    expect(container.querySelector('canvas.login-dot-canvas')).toBeInTheDocument();
    expect(screen.getByTestId('login-brand-title')).toHaveTextContent('Enterprise Admin');
    expect(screen.getByPlaceholderText('请输入用户名')).toBeInTheDocument();
    expect(screen.getByPlaceholderText('请输入密码')).toBeInTheDocument();
    expect(screen.getByRole('checkbox', { name: '记住登录状态' })).not.toBeChecked();
    expect(screen.getByRole('button', { name: /登\s*录/ })).toBeInTheDocument();
    expect(screen.getByRole('button', { name: '中文' })).toHaveAttribute('aria-pressed', 'true');
    expect(screen.getByRole('button', { name: 'EN' })).toHaveAttribute('aria-pressed', 'false');
  });

  it('validates required fields and submits trimmed credentials with rememberMe', async () => {
    mockLogin.mockResolvedValue(undefined);
    const user = userEvent.setup({ delay: null });

    renderLoginPage('zh-CN');

    await user.click(screen.getByRole('button', { name: /登\s*录/ }));
    expect(await screen.findByText('请输入用户名')).toBeInTheDocument();
    expect(await screen.findByText('请输入密码')).toBeInTheDocument();
    expect(mockLogin).not.toHaveBeenCalled();

    await user.type(screen.getByPlaceholderText('请输入用户名'), '  admin  ');
    await user.type(screen.getByPlaceholderText('请输入密码'), 'Pass1234!');
    await user.click(screen.getByRole('checkbox', { name: '记住登录状态' }));
    await user.click(screen.getByRole('button', { name: /登\s*录/ }));

    await waitFor(() => {
      expect(mockLogin).toHaveBeenCalledWith({
        userName: 'admin',
        password: 'Pass1234!',
        rememberMe: true,
      });
    });
  });

  it('switches locale when clicking the inactive language button', async () => {
    const user = userEvent.setup({ delay: null });

    renderLoginPage('zh-CN');

    await user.click(screen.getByRole('button', { name: '中文' }));
    expect(mockSwitchLocale).not.toHaveBeenCalled();

    await user.click(screen.getByRole('button', { name: 'EN' }));
    expect(mockSwitchLocale).toHaveBeenCalledWith('en-US');
  });

  it('shows Caps Lock indicator on password field and clears it on blur', () => {
    renderLoginPage('zh-CN');

    const passwordInput = screen.getByPlaceholderText('请输入密码');
    expect(screen.queryByText('已开启大写锁定')).not.toBeInTheDocument();

    fireEvent.keyDown(passwordInput, { key: 'A', modifierCapsLock: true });
    expect(screen.getByText('已开启大写锁定')).toBeInTheDocument();

    fireEvent.blur(passwordInput);
    expect(screen.queryByText('已开启大写锁定')).not.toBeInTheDocument();
  });
});
