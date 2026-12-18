import { createContext, useContext } from 'react';
import type { LayoutPreferences, ResolvedNavTheme } from '../layout/layoutSettings';

export interface AppearancePersistenceHandlers {
  onPatch: (patch: Partial<LayoutPreferences>, next: LayoutPreferences) => void;
  onReset: () => void;
}

export interface LayoutSettingsContextValue {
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

export interface ThemeSettingsContextValue {
  resolvedNavTheme: ResolvedNavTheme;
  colorPrimary?: string;
}

export const ThemeSettingsContext = createContext<ThemeSettingsContextValue | null>(null);
export const LayoutSettingsContext = createContext<LayoutSettingsContextValue | null>(null);

export function useThemeSettings(): ThemeSettingsContextValue {
  const ctx = useContext(ThemeSettingsContext);
  if (!ctx) {
    throw new Error('useThemeSettings must be used within LayoutSettingsProvider');
  }
  return ctx;
}

export function useLayoutSettings(): LayoutSettingsContextValue {
  const ctx = useContext(LayoutSettingsContext);
  if (!ctx) {
    throw new Error('useLayoutSettings must be used within LayoutSettingsProvider');
  }
  return ctx;
}
