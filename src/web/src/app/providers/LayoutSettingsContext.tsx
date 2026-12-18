import React, { createContext, useCallback, useContext, useEffect, useMemo, useRef, useState } from 'react';
import {
  areLayoutPreferencesEqual,
  clearUserLayoutPreferences,
  DEFAULT_LAYOUT_PREFERENCES,
  loadUserLayoutPreferences,
  patchLayoutPreferences,
  resolveEffectiveNavTheme,
  sanitizeLayoutPreferences,
  saveUserLayoutPreferences,
  type LayoutPreferences,
  type ResolvedNavTheme,
} from '../layout/layoutSettings';

interface AppearancePersistenceHandlers {
  onPatch: (patch: Partial<LayoutPreferences>, next: LayoutPreferences) => void;
  onReset: () => void;
}

interface LayoutSettingsContextValue {
  settings: LayoutPreferences;
  resolvedNavTheme: ResolvedNavTheme;
  bindUser: (userId: string | null) => void;
  updateSettings: (patch: Partial<LayoutPreferences>) => void;
  resetSettings: () => void;
  applyRemoteSettings: (
    effective: Record<string, unknown>,
    overrides?: Record<string, unknown>,
    expectedUserId?: string,
  ) => void;
  registerPersistence: (handlers: AppearancePersistenceHandlers | null) => void;
}

interface ThemeSettingsContextValue {
  resolvedNavTheme: ResolvedNavTheme;
  colorPrimary?: string;
}

const ThemeSettingsContext = createContext<ThemeSettingsContextValue | null>(null);
const LayoutSettingsContext = createContext<LayoutSettingsContextValue | null>(null);

function readDeviceDark(): boolean {
  if (typeof window === 'undefined' || typeof window.matchMedia !== 'function') {
    return false;
  }
  return window.matchMedia('(prefers-color-scheme: dark)').matches;
}

export const LayoutSettingsProvider: React.FC<{ children: React.ReactNode }> = ({ children }) => {
  const [activeUserId, setActiveUserId] = useState<string | null>(null);
  const activeUserIdRef = useRef<string | null>(null);
  const [settings, setSettings] = useState<LayoutPreferences>(DEFAULT_LAYOUT_PREFERENCES);
  const settingsRef = useRef<LayoutPreferences>(DEFAULT_LAYOUT_PREFERENCES);
  const persistenceRef = useRef<AppearancePersistenceHandlers | null>(null);
  const [deviceDark, setDeviceDark] = useState<boolean>(readDeviceDark);

  useEffect(() => {
    if (typeof window === 'undefined' || typeof window.matchMedia !== 'function') return;
    const mq = window.matchMedia('(prefers-color-scheme: dark)');
    const onChange = (event: MediaQueryListEvent) => setDeviceDark(event.matches);
    mq.addEventListener('change', onChange);
    return () => mq.removeEventListener('change', onChange);
  }, []);

  const registerPersistence = useCallback((handlers: AppearancePersistenceHandlers | null) => {
    persistenceRef.current = handlers;
  }, []);

  const bindUser = useCallback((userId: string | null) => {
    activeUserIdRef.current = userId;
    const next = userId ? loadUserLayoutPreferences(userId) : DEFAULT_LAYOUT_PREFERENCES;
    settingsRef.current = next;
    setActiveUserId(userId);
    setSettings(next);
  }, []);

  const applyRemoteSettings = useCallback(
    (
      effective: Record<string, unknown>,
      overrides?: Record<string, unknown>,
      expectedUserId?: string,
    ) => {
      const currentUserId = activeUserIdRef.current;
      if (!currentUserId || (expectedUserId && currentUserId !== expectedUserId)) {
        return;
      }
      // Keep colorPrimary undefined when user has no explicit override so site brand color stays reactive
      const normalizedRaw: Record<string, unknown> = { ...effective };
      if (overrides && typeof overrides.colorPrimary !== 'string') {
        delete normalizedRaw.colorPrimary;
      }
      const sanitized = sanitizeLayoutPreferences(normalizedRaw);
      if (!areLayoutPreferencesEqual(settingsRef.current, sanitized)) {
        settingsRef.current = sanitized;
        setSettings(sanitized);
      }
      saveUserLayoutPreferences(currentUserId, sanitized);
    },
    [],
  );

  const updateSettings = useCallback((patch: Partial<LayoutPreferences>) => {
    const prev = settingsRef.current;
    const next = patchLayoutPreferences(prev, patch);
    if (areLayoutPreferencesEqual(prev, next)) {
      return;
    }
    settingsRef.current = next;
    setSettings(next);
    const currentUserId = activeUserIdRef.current;
    if (currentUserId) {
      saveUserLayoutPreferences(currentUserId, next);
    }
    persistenceRef.current?.onPatch(patch, next);
  }, []);

  const resetSettings = useCallback(() => {
    const currentUserId = activeUserIdRef.current;
    if (currentUserId) {
      clearUserLayoutPreferences(currentUserId);
    }
    settingsRef.current = DEFAULT_LAYOUT_PREFERENCES;
    setSettings(DEFAULT_LAYOUT_PREFERENCES);
    persistenceRef.current?.onReset();
  }, []);

  const resolvedNavTheme = resolveEffectiveNavTheme(settings.navTheme, deviceDark);

  useEffect(() => {
    const root = document.documentElement;
    if (activeUserId) {
      root.dataset.navTheme = resolvedNavTheme;
      root.dataset.proLayout = settings.layout;
    } else {
      delete root.dataset.navTheme;
      delete root.dataset.proLayout;
    }
  }, [activeUserId, resolvedNavTheme, settings.layout]);

  const themeValue = useMemo<ThemeSettingsContextValue>(
    () => ({
      resolvedNavTheme,
      colorPrimary: settings.colorPrimary,
    }),
    [resolvedNavTheme, settings.colorPrimary],
  );

  const value = useMemo<LayoutSettingsContextValue>(
    () => ({
      settings,
      resolvedNavTheme,
      bindUser,
      updateSettings,
      resetSettings,
      applyRemoteSettings,
      registerPersistence,
    }),
    [applyRemoteSettings, bindUser, registerPersistence, resetSettings, resolvedNavTheme, settings, updateSettings],
  );

  return (
    <ThemeSettingsContext.Provider value={themeValue}>
      <LayoutSettingsContext.Provider value={value}>{children}</LayoutSettingsContext.Provider>
    </ThemeSettingsContext.Provider>
  );
};

// eslint-disable-next-line react-refresh/only-export-components
export function useThemeSettings(): ThemeSettingsContextValue {
  const ctx = useContext(ThemeSettingsContext);
  if (!ctx) {
    throw new Error('useThemeSettings must be used within LayoutSettingsProvider');
  }
  return ctx;
}

// eslint-disable-next-line react-refresh/only-export-components
export function useLayoutSettings(): LayoutSettingsContextValue {
  const ctx = useContext(LayoutSettingsContext);
  if (!ctx) {
    throw new Error('useLayoutSettings must be used within LayoutSettingsProvider');
  }
  return ctx;
}
