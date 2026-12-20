import { createContext, useContext, useMemo } from 'react';
import type { CurrencyCode } from '@/api/types';
import type { TablePreference, UserPreferencesDto } from '@/features/profile/types';
import type { AppLocale } from '@/shared/i18n';
import {
  formatCurrency as baseFormatCurrency,
  formatDateOnly as baseFormatDateOnly,
  formatDateTime as baseFormatDateTime,
  formatNumber as baseFormatNumber,
  toUtcDateRange as baseToUtcDateRange,
  type DisplayFormatConfig,
} from '@/shared/utils/format';

export interface HomeWorkbenchPreferences {
  defaultHomePath?: string;
  favorites: string[];
  cardOrder: string[];
  hiddenCards: string[];
}

export interface UserPreferencesContextValue {
  preferences: UserPreferencesDto | null;
  displayConfig: DisplayFormatConfig;
  homePreferences: HomeWorkbenchPreferences;
  isLoading: boolean;
  isError: boolean;
  error: unknown;
  refetch: () => Promise<void>;
  getTablePreference: (tableKey: string) => TablePreference;
  saveTablePreference: (tableKey: string, pref: TablePreference | null) => void;
  saveHomePreference: (patch: Partial<Record<'favorites' | 'cardOrder' | 'hiddenCards', string[] | null>>) => void;
  switchLocale: (nextLocale: AppLocale) => Promise<void>;
}

export const DEFAULT_DISPLAY: DisplayFormatConfig = {
  locale: 'zh-CN',
  timezone: 'Asia/Shanghai',
  dateFormat: 'YYYY-MM-DD',
};

export const EMPTY_TABLE_PREF: TablePreference = {};
export const EMPTY_HOME_PREF: HomeWorkbenchPreferences = {
  favorites: [],
  cardOrder: [],
  hiddenCards: [],
};

export const UserPreferencesContext = createContext<UserPreferencesContextValue>({
  preferences: null,
  displayConfig: DEFAULT_DISPLAY,
  homePreferences: EMPTY_HOME_PREF,
  isLoading: false,
  isError: false,
  error: null,
  refetch: async () => {},
  getTablePreference: () => EMPTY_TABLE_PREF,
  saveTablePreference: () => {},
  saveHomePreference: () => {},
  switchLocale: async () => {},
});

/** Narrow context for components that only depend on locale/timezone formatting. */
export const DisplayFormatContext = createContext<DisplayFormatConfig>(DEFAULT_DISPLAY);

export function useUserPreferences(): UserPreferencesContextValue {
  return useContext(UserPreferencesContext);
}

/**
 * Reactive display formatter bound to the active user's effective timezone, locale, and dateFormat.
 * Components calling this hook re-render automatically when site defaults or user preferences change.
 */
export function useDisplayFormat() {
  const displayConfig = useContext(DisplayFormatContext);

  return useMemo(
    () => ({
      displayConfig,
      formatDateTime: (utcIso: string | null | undefined, pattern?: string) =>
        baseFormatDateTime(utcIso, pattern, {
          timezone: displayConfig.timezone,
          dateFormat: displayConfig.dateFormat,
        }),
      formatDateOnly: (ymd: string | null | undefined) =>
        baseFormatDateOnly(ymd, displayConfig.dateFormat),
      formatNumber: (value: number | string | null | undefined, options?: Intl.NumberFormatOptions) =>
        baseFormatNumber(value, { ...options, locale: displayConfig.locale }),
      formatCurrency: (amount: string | null | undefined, currency: CurrencyCode = 'CNY') =>
        baseFormatCurrency(amount, currency, { locale: displayConfig.locale }),
      toUtcDateRange: (startYmd?: string | null, endYmd?: string | null) =>
        baseToUtcDateRange(startYmd, endYmd, displayConfig.timezone),
    }),
    [displayConfig],
  );
}
