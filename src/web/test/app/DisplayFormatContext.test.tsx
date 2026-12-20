import React, { useMemo, useState } from 'react';
import { fireEvent, render, screen } from '@testing-library/react';
import { describe, expect, it, vi } from 'vitest';
import {
  DEFAULT_DISPLAY,
  DisplayFormatContext,
  UserPreferencesContext,
  type UserPreferencesContextValue,
  useDisplayFormat,
} from '@/app/providers/UserPreferencesContext';

describe('DisplayFormatContext', () => {
  it('does not rerender format consumers when unrelated preferences change', () => {
    const renderSpy = vi.fn();

    const Consumer: React.FC = React.memo(() => {
      const { formatDateOnly } = useDisplayFormat();
      renderSpy();
      return <span>{formatDateOnly('2026-12-19')}</span>;
    });

    const Harness: React.FC = () => {
      const [revision, setRevision] = useState(0);
      const preferences = useMemo<UserPreferencesContextValue>(
        () => ({
          preferences: null,
          displayConfig: DEFAULT_DISPLAY,
          homePreferences: {
            favorites: revision ? ['menu.jobs'] : [],
            cardOrder: [],
            hiddenCards: [],
          },
          isLoading: false,
          isError: false,
          error: null,
          refetch: async () => {},
          getTablePreference: () => ({}),
          saveTablePreference: () => {},
          saveHomePreference: () => {},
          switchLocale: async () => {},
        }),
        [revision],
      );

      return (
        <DisplayFormatContext.Provider value={DEFAULT_DISPLAY}>
          <UserPreferencesContext.Provider value={preferences}>
            <Consumer />
            <button type="button" onClick={() => setRevision((value) => value + 1)}>
              update home preferences
            </button>
          </UserPreferencesContext.Provider>
        </DisplayFormatContext.Provider>
      );
    };

    render(<Harness />);
    expect(screen.getByText('2026-12-19')).toBeInTheDocument();
    expect(renderSpy).toHaveBeenCalledTimes(1);

    fireEvent.click(screen.getByRole('button', { name: 'update home preferences' }));
    expect(renderSpy).toHaveBeenCalledTimes(1);
  });
});
