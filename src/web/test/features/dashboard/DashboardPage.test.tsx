import React from 'react';
import { render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { MemoryRouter } from 'react-router-dom';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { DashboardPage } from '@/features/dashboard/pages/DashboardPage';
import { I18nProvider } from '@/shared/i18n';

const mockSaveHomePreference = vi.fn();
let mockHomePreferences: {
  favorites: string[];
  hiddenCards: string[];
  cardOrder: string[];
} = {
  favorites: [],
  hiddenCards: [],
  cardOrder: [],
};

vi.mock('@/app/providers/AuthContext', () => ({
  useAuth: () => ({
    user: {
      id: 'u-1',
      userName: 'alice',
      displayName: 'Alice',
      departmentName: 'Engineering',
      roles: ['Admin'],
    },
    hasPermission: () => true,
    accessibleRoutes: [],
    hasMenuPath: () => true,
    menus: [],
    isModuleEnabled: () => true,
  }),
}));

vi.mock('@/app/providers/UserPreferencesContext', () => ({
  useUserPreferences: () => ({
    homePreferences: mockHomePreferences,
    saveHomePreference: mockSaveHomePreference,
  }),
}));

vi.mock('@/app/router/features', () => {
  const CardAlpha: React.FC = () => <div>Alpha Card Body</div>;
  const CardBeta: React.FC = () => <div>Beta Card Body</div>;
  return {
    dashboardWidgets: [],
    dashboardShortcuts: [],
    dashboardCards: [
      {
        key: 'card.alpha',
        titleKey: 'dashboard.cardRecentJobsTitle',
        defaultOrder: 1,
        Component: CardAlpha,
      },
      {
        key: 'card.beta',
        titleKey: 'dashboard.cardPendingAckTitle',
        defaultOrder: 2,
        Component: CardBeta,
      },
    ],
  };
});

describe('DashboardPage workbench customization', () => {
  beforeEach(() => {
    mockSaveHomePreference.mockReset();
    mockHomePreferences = {
      favorites: [],
      hiddenCards: [],
      cardOrder: [],
    };
  });

  it('toggles card visibility, reorders cards via Move Down, and resets layout in customize drawer', async () => {
    const user = userEvent.setup({ delay: null });

    render(
      <MemoryRouter>
        <I18nProvider locale="en-US">
          <DashboardPage />
        </I18nProvider>
      </MemoryRouter>,
    );

    expect(screen.getByText('Alpha Card Body')).toBeInTheDocument();
    expect(screen.getByText('Beta Card Body')).toBeInTheDocument();

    await user.click(screen.getByTestId('dashboard-customize-btn'));
    expect(await screen.findByText('Workbench Card Layout')).toBeInTheDocument();

    const alphaRow = screen.getByTestId('customize-card-row-card.alpha');
    expect(alphaRow).toBeInTheDocument();

    // Drag handle is accessible via sortable role description
    const alphaDragHandle = screen.getByRole('button', {
      name: /reorder My Recent Jobs/i,
    });
    expect(alphaDragHandle).toHaveAttribute('aria-roledescription', 'sortable');

    // Toggle visibility switch for My Recent Jobs
    await user.click(screen.getByRole('switch', { name: 'My Recent Jobs' }));
    await waitFor(() => {
      expect(mockSaveHomePreference).toHaveBeenCalledWith({
        hiddenCards: ['card.alpha'],
      });
    });

    // Move first card down
    const moveDownButtons = screen.getAllByRole('button', { name: 'Move down' });
    await user.click(moveDownButtons[0]!);
    await waitFor(() => {
      expect(mockSaveHomePreference).toHaveBeenCalledWith({
        cardOrder: ['card.beta', 'card.alpha', 'core.authorized-entries'],
      });
    });

    // Reset layout
    await user.click(screen.getByRole('button', { name: /Reset Cards/i }));
    await waitFor(() => {
      expect(mockSaveHomePreference).toHaveBeenCalledWith({
        cardOrder: null,
        hiddenCards: null,
      });
    });
  });
});
