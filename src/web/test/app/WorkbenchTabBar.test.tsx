import { fireEvent, render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { App as AntdApp } from 'antd';
import { MemoryRouter, Route, Routes, useNavigate } from 'react-router-dom';
import { describe, expect, it, vi } from 'vitest';
import { WorkbenchTabBar, type WorkbenchTabItem } from '@/app/layout/WorkbenchTabBar';
import { DirtyGuardProvider } from '@/shared/hooks/useDirtyGuard';
import { I18nProvider } from '@/shared/i18n';

const ALLOWED_PATHS = new Set(['/', '/users', '/roles', '/audit']);

function TabBarHarness() {
  const navigate = useNavigate();

  const resolveTabTitle = (tab: WorkbenchTabItem) => {
    if (tab.key === '/') return 'Dashboard';
    if (tab.key === '/users') return 'Users';
    if (tab.key === '/roles') return 'Roles';
    if (tab.key === '/audit') return 'Audit';
    return tab.fallbackTitle;
  };

  return (
    <div>
      <WorkbenchTabBar
        resolveTabTitle={resolveTabTitle}
        allowedPaths={ALLOWED_PATHS}
        isRouteAllowed={(p) => ALLOWED_PATHS.has(p)}
        fullscreen={false}
        onToggleFullscreen={vi.fn()}
        onRefreshCurrentTab={vi.fn()}
        currentFallbackTitle="Dashboard"
      />
      <Routes>
        <Route path="*" element={null} />
      </Routes>
      <button type="button" onClick={() => navigate('/users')}>
        Go Users
      </button>
      <button type="button" onClick={() => navigate('/roles')}>
        Go Roles
      </button>
      <button type="button" onClick={() => navigate('/audit')}>
        Go Audit
      </button>
    </div>
  );
}

function renderHarness() {
  return render(
    <MemoryRouter initialEntries={['/']}>
      <I18nProvider locale="en-US">
        <AntdApp>
          <DirtyGuardProvider>
            <TabBarHarness />
          </DirtyGuardProvider>
        </AntdApp>
      </I18nProvider>
    </MemoryRouter>,
  );
}

describe('WorkbenchTabBar', () => {
  it('opens tabs on navigation and supports middle-click closing on non-pinned tabs', async () => {
    const user = userEvent.setup({ delay: null });
    renderHarness();

    await user.click(screen.getByRole('button', { name: 'Go Users' }));
    await user.click(screen.getByRole('button', { name: 'Go Roles' }));

    const homeTab = screen.getByTestId('workbench-tab-/');
    const usersTab = screen.getByTestId('workbench-tab-/users');
    const rolesTab = screen.getByTestId('workbench-tab-/roles');

    expect(rolesTab).toHaveAttribute('aria-selected', 'true');
    expect(rolesTab).toHaveClass('workbench-tab-active');

    // Middle click pinned home tab does not close it
    fireEvent(homeTab, new MouseEvent('auxclick', { bubbles: true, button: 1 }));
    expect(screen.getByTestId('workbench-tab-/')).toBeInTheDocument();

    // Middle click non-pinned Users tab closes it
    fireEvent(usersTab, new MouseEvent('auxclick', { bubbles: true, button: 1 }));
    expect(screen.queryByTestId('workbench-tab-/users')).not.toBeInTheDocument();
  });

  it('supports closing all closable tabs via tab context menu', async () => {
    const user = userEvent.setup({ delay: null });
    renderHarness();

    await user.click(screen.getByRole('button', { name: 'Go Users' }));
    await user.click(screen.getByRole('button', { name: 'Go Audit' }));

    expect(screen.getByTestId('workbench-tab-/users')).toBeInTheDocument();
    expect(screen.getByTestId('workbench-tab-/audit')).toBeInTheDocument();

    fireEvent.contextMenu(screen.getByTestId('workbench-tab-/users'));
    const closeAllItem = await screen.findByText('Close All Tabs');
    await user.click(closeAllItem);

    expect(screen.queryByTestId('workbench-tab-/users')).not.toBeInTheDocument();
    expect(screen.queryByTestId('workbench-tab-/audit')).not.toBeInTheDocument();
    expect(screen.getByTestId('workbench-tab-/')).toBeInTheDocument();
  });
});
