import React, { createContext, useCallback, useContext, useEffect, useMemo, useRef, useState } from 'react';
import {
  areLayoutPreferencesEqual,
  clearUserLayoutPreferences,
  DEFAULT_LAYOUT_PREFERENCES,
  loadUserLayoutPreferences,
  patchLayoutPreferences,
  sanitizeLayoutPreferences,
  saveUserLayoutPreferences,
  type LayoutPreferences,
} from './layoutSettings';

interface AppearancePersistenceHandlers {
  onPatch: (next: LayoutPreferences) => void;
  onReset: () => void;
}

interface LayoutSettingsContextValue {
  settings: LayoutPreferences;
  bindUser: (userId: string | null) => void;
  updateSettings: (patch: Partial<LayoutPreferences>) => void;
  resetSettings: () => void;
  applyRemoteSettings: (raw: Record<string, unknown>) => void;
  registerPersistence: (handlers: AppearancePersistenceHandlers | null) => void;
}

const LayoutSettingsContext = createContext<LayoutSettingsContextValue | null>(null);

export const LayoutSettingsProvider: React.FC<{ children: React.ReactNode }> = ({ children }) => {
  const [activeUserId, setActiveUserId] = useState<string | null>(null);
  const [settings, setSettings] = useState<LayoutPreferences>(DEFAULT_LAYOUT_PREFERENCES);
  const settingsRef = useRef<LayoutPreferences>(DEFAULT_LAYOUT_PREFERENCES);
  const persistenceRef = useRef<AppearancePersistenceHandlers | null>(null);

  const registerPersistence = useCallback((handlers: AppearancePersistenceHandlers | null) => {
    persistenceRef.current = handlers;
  }, []);

  const bindUser = useCallback((userId: string | null) => {
    const next = userId ? loadUserLayoutPreferences(userId) : DEFAULT_LAYOUT_PREFERENCES;
    settingsRef.current = next;
    setActiveUserId(userId);
    setSettings(next);
  }, []);

  const applyRemoteSettings = useCallback(
    (raw: Record<string, unknown>) => {
      const sanitized = sanitizeLayoutPreferences(raw);
      if (!areLayoutPreferencesEqual(settingsRef.current, sanitized)) {
        settingsRef.current = sanitized;
        setSettings(sanitized);
      }
      if (activeUserId) {
        saveUserLayoutPreferences(activeUserId, sanitized);
      }
    },
    [activeUserId],
  );

  const updateSettings = useCallback(
    (patch: Partial<LayoutPreferences>) => {
      const prev = settingsRef.current;
      const next = patchLayoutPreferences(prev, patch);
      if (areLayoutPreferencesEqual(prev, next)) {
        return;
      }
      settingsRef.current = next;
      setSettings(next);
      if (activeUserId) {
        saveUserLayoutPreferences(activeUserId, next);
      }
      persistenceRef.current?.onPatch(next);
    },
    [activeUserId],
  );

  const resetSettings = useCallback(() => {
    if (activeUserId) {
      clearUserLayoutPreferences(activeUserId);
    }
    settingsRef.current = DEFAULT_LAYOUT_PREFERENCES;
    setSettings(DEFAULT_LAYOUT_PREFERENCES);
    persistenceRef.current?.onReset();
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
  }, [activeUserId, settings.layout, settings.navTheme]);

  const value = useMemo<LayoutSettingsContextValue>(
    () => ({
      settings,
      bindUser,
      updateSettings,
      resetSettings,
      applyRemoteSettings,
      registerPersistence,
    }),
    [applyRemoteSettings, bindUser, registerPersistence, resetSettings, settings, updateSettings],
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
