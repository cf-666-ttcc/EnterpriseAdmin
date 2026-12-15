import React, { createContext, useCallback, useContext, useEffect, useMemo, useState } from 'react';
import {
  areLayoutPreferencesEqual,
  clearUserLayoutPreferences,
  DEFAULT_LAYOUT_PREFERENCES,
  loadUserLayoutPreferences,
  sanitizeLayoutPreferences,
  saveUserLayoutPreferences,
  type LayoutPreferences,
} from './layoutSettings';

interface LayoutSettingsContextValue {
  settings: LayoutPreferences;
  bindUser: (userId: string | null) => void;
  updateSettings: (next: unknown) => void;
  resetSettings: () => void;
}

const LayoutSettingsContext = createContext<LayoutSettingsContextValue | null>(null);

export const LayoutSettingsProvider: React.FC<{ children: React.ReactNode }> = ({ children }) => {
  const [activeUserId, setActiveUserId] = useState<string | null>(null);
  const [settings, setSettings] = useState<LayoutPreferences>(DEFAULT_LAYOUT_PREFERENCES);

  const bindUser = useCallback((userId: string | null) => {
    setActiveUserId(userId);
    setSettings(userId ? loadUserLayoutPreferences(userId) : DEFAULT_LAYOUT_PREFERENCES);
  }, []);

  const updateSettings = useCallback(
    (next: unknown) => {
      const sanitized = sanitizeLayoutPreferences(next);
      setSettings((prev) => {
        if (areLayoutPreferencesEqual(prev, sanitized)) {
          return prev;
        }
        if (activeUserId) {
          saveUserLayoutPreferences(activeUserId, sanitized);
        }
        return sanitized;
      });
    },
    [activeUserId],
  );

  const resetSettings = useCallback(() => {
    if (activeUserId) {
      clearUserLayoutPreferences(activeUserId);
    }
    setSettings(DEFAULT_LAYOUT_PREFERENCES);
  }, [activeUserId]);

  useEffect(() => {
    const root = document.documentElement;
    if (activeUserId) {
      root.dataset.navTheme = settings.navTheme;
      root.dataset.proLayout = settings.layout;
    } else {
      delete root.dataset.navTheme;
      delete root.dataset.proLayout;
    }

    const body = document.body;
    if (activeUserId && settings.colorWeak) {
      body.style.filter = 'invert(80%)';
    } else {
      body.style.filter = '';
      delete body.dataset.prosettingdrawer;
    }
  }, [activeUserId, settings.colorWeak, settings.layout, settings.navTheme]);

  const value = useMemo<LayoutSettingsContextValue>(
    () => ({ settings, bindUser, updateSettings, resetSettings }),
    [bindUser, resetSettings, settings, updateSettings],
  );

  return <LayoutSettingsContext.Provider value={value}>{children}</LayoutSettingsContext.Provider>;
};

// eslint-disable-next-line react-refresh/only-export-components
export function useLayoutSettings(): LayoutSettingsContextValue {
  const ctx = useContext(LayoutSettingsContext);
  if (!ctx) {
    throw new Error('useLayoutSettings must be used within LayoutSettingsProvider');
  }
  return ctx;
}
