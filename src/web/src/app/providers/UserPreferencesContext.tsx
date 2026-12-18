import React, { createContext, useCallback, useContext, useEffect, useMemo, useRef } from 'react';
import dayjs from 'dayjs';
import 'dayjs/locale/zh-cn';
import 'dayjs/locale/en';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { useAuth } from './AuthContext';
import { useSiteBrand } from './BrandContext';
import { useLayoutSettings } from './LayoutSettingsContext';
import type { LayoutPreferences } from '../layout/layoutSettings';
import { profileApi } from '@/features/profile/api';
import { profileKeys } from '@/features/profile/api/queryKeys';
import type { TablePreference, UserPreferencesDto } from '@/features/profile/types';
import {
  formatCurrency as baseFormatCurrency,
  formatDateOnly as baseFormatDateOnly,
  formatDateTime as baseFormatDateTime,
  formatNumber as baseFormatNumber,
  setDisplayFormatConfig,
  toUtcDateRange as baseToUtcDateRange,
  type DisplayFormatConfig,
} from '@/shared/utils/format';
import type { CurrencyCode } from '@/api/types';
import { normalizeLocale, type AppLocale } from '@/shared/i18n';

export interface HomeWorkbenchPreferences {
  defaultHomePath?: string;
  favorites: string[];
  cardOrder: string[];
  hiddenCards: string[];
}

interface UserPreferencesContextValue {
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

const DEFAULT_DISPLAY: DisplayFormatConfig = {
  locale: 'zh-CN',
  timezone: 'Asia/Shanghai',
  dateFormat: 'YYYY-MM-DD',
};

const EMPTY_TABLE_PREF: TablePreference = {};
const EMPTY_HOME_PREF: HomeWorkbenchPreferences = {
  favorites: [],
  cardOrder: [],
  hiddenCards: [],
};

const UserPreferencesContext = createContext<UserPreferencesContextValue>({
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

function toStringArray(raw: unknown): string[] {
  if (!Array.isArray(raw)) return [];
  return raw.filter((item): item is string => typeof item === 'string' && item.trim().length > 0);
}

/**
 * Maps only the touched appearance keys onto the server PATCH payload so editing
 * unrelated layout toggles never overwrites an inherited site BrandPrimaryColor.
 */
function toPatchAppearancePayload(
  patch: Partial<LayoutPreferences>,
  next: LayoutPreferences,
): Record<string, unknown> {
  const payload: Record<string, unknown> = {};
  if ('navTheme' in patch) payload.navTheme = next.navTheme;
  if ('colorPrimary' in patch) payload.colorPrimary = next.colorPrimary ?? null;
  if ('layout' in patch) {
    payload.layout = next.layout;
    payload.contentWidth = next.contentWidth;
    payload.splitMenus = next.splitMenus;
    payload.fixSiderbar = next.fixSiderbar;
  }
  if ('contentWidth' in patch) payload.contentWidth = next.contentWidth;
  if ('fixedHeader' in patch) payload.fixedHeader = next.fixedHeader;
  if ('fixSiderbar' in patch) payload.fixSiderbar = next.fixSiderbar;
  if ('siderMenuType' in patch) payload.siderMenuType = next.siderMenuType;
  if ('splitMenus' in patch) payload.splitMenus = next.splitMenus;
  if ('siderCollapsed' in patch) payload.siderCollapsed = next.siderCollapsed;
  if ('tableDensity' in patch) payload.tableDensity = next.tableDensity;
  if ('footerRender' in patch) payload.footerRender = next.footerRender !== false;
  if ('menuHeaderRender' in patch) payload.menuHeaderRender = next.menuHeaderRender !== false;
  return payload;
}

export const UserPreferencesProvider: React.FC<{
  children: React.ReactNode;
  onLocaleChange?: (locale: AppLocale) => void;
}> = ({ children, onLocaleChange }) => {
  const { status, user, sessionGeneration } = useAuth();
  const brand = useSiteBrand();
  const { applyRemoteSettings, registerPersistence } = useLayoutSettings();
  const queryClient = useQueryClient();
  const isAuthenticated = status === 'authenticated' && Boolean(user?.id);
  const currentUserId = user?.id ?? null;

  const prefsQuery = useQuery<UserPreferencesDto | null>({
    queryKey: [...profileKeys.preferences, currentUserId ?? 'anonymous'],
    queryFn: ({ signal }) =>
      profileApi.getPreferences(signal, {
        suppressUnauthorizedHandler: true,
        suppressGlobalError: true,
      }),
    enabled: isAuthenticated,
    staleTime: 60_000,
    retry: false,
  });

  const preferences = isAuthenticated ? (prefsQuery.data ?? null) : null;
  const activeUserIdRef = useRef<string | null>(currentUserId);
  const sessionGenRef = useRef(sessionGeneration);
  const appearanceRowVersionRef = useRef<string | null>(null);
  const tablesRowVersionRef = useRef<string | null>(null);
  const homeRowVersionRef = useRef<string | null>(null);
  const localeRowVersionRef = useRef<string | null>(null);
  const tableQueueRef = useRef<Promise<void>>(Promise.resolve());
  const homeQueueRef = useRef<Promise<void>>(Promise.resolve());
  const tableWriteSeqRef = useRef(0);
  const homeWriteSeqRef = useRef(0);

  useEffect(() => {
    activeUserIdRef.current = currentUserId;
    sessionGenRef.current = sessionGeneration;
    if (!currentUserId) {
      appearanceRowVersionRef.current = null;
      tablesRowVersionRef.current = null;
      homeRowVersionRef.current = null;
      localeRowVersionRef.current = null;
      tableQueueRef.current = Promise.resolve();
      homeQueueRef.current = Promise.resolve();
      tableWriteSeqRef.current += 1;
      homeWriteSeqRef.current += 1;
    }
  }, [currentUserId, sessionGeneration]);

  useEffect(() => {
    appearanceRowVersionRef.current = preferences?.appearance.rowVersion ?? null;
  }, [preferences?.appearance.rowVersion]);

  useEffect(() => {
    tablesRowVersionRef.current = preferences?.tables?.rowVersion ?? null;
  }, [preferences?.tables?.rowVersion]);

  useEffect(() => {
    homeRowVersionRef.current = preferences?.home?.rowVersion ?? null;
  }, [preferences?.home?.rowVersion]);

  useEffect(() => {
    localeRowVersionRef.current = preferences?.locale?.rowVersion ?? null;
  }, [preferences?.locale?.rowVersion]);

  const displayConfig = useMemo<DisplayFormatConfig>(() => {
    const eff = preferences?.locale.effective;
    return {
      locale:
        typeof eff?.locale === 'string'
          ? eff.locale
          : brand.defaultLocale || DEFAULT_DISPLAY.locale,
      timezone:
        typeof eff?.timezone === 'string'
          ? eff.timezone
          : brand.defaultTimezone || DEFAULT_DISPLAY.timezone,
      dateFormat:
        typeof eff?.dateFormat === 'string'
          ? eff.dateFormat
          : brand.defaultDateFormat || DEFAULT_DISPLAY.dateFormat,
    };
  }, [
    brand.defaultDateFormat,
    brand.defaultLocale,
    brand.defaultTimezone,
    preferences?.locale.effective,
  ]);

  const homePreferences = useMemo<HomeWorkbenchPreferences>(() => {
    const eff = preferences?.home.effective;
    if (!eff) return EMPTY_HOME_PREF;
    return {
      defaultHomePath: typeof eff.defaultHomePath === 'string' ? eff.defaultHomePath : undefined,
      favorites: toStringArray(eff.favorites),
      cardOrder: toStringArray(eff.cardOrder),
      hiddenCards: toStringArray(eff.hiddenCards),
    };
  }, [preferences?.home.effective]);

  // Synchronize shared formatter, dayjs locale, and root ConfigProvider/I18nProvider locale
  useEffect(() => {
    if (!isAuthenticated) {
      const publicLocale = normalizeLocale(brand.defaultLocale);
      setDisplayFormatConfig({
        locale: publicLocale,
        timezone: brand.defaultTimezone || DEFAULT_DISPLAY.timezone,
        dateFormat: brand.defaultDateFormat || DEFAULT_DISPLAY.dateFormat,
      });
      dayjs.locale(publicLocale === 'en-US' ? 'en' : 'zh-cn');
      onLocaleChange?.(publicLocale);
      return;
    }
    setDisplayFormatConfig(displayConfig);
    const nextLocale = normalizeLocale(displayConfig.locale);
    dayjs.locale(nextLocale === 'en-US' ? 'en' : 'zh-cn');
    onLocaleChange?.(nextLocale);
  }, [
    brand.defaultDateFormat,
    brand.defaultLocale,
    brand.defaultTimezone,
    displayConfig,
    isAuthenticated,
    onLocaleChange,
  ]);

  // Apply persisted server appearance preferences ONLY when the appearance group itself changes
  const appearanceRowVersion = preferences?.appearance.rowVersion;
  const appearanceEffective = preferences?.appearance.effective;
  const appearanceOverrides = preferences?.appearance.overrides;
  useEffect(() => {
    if (!isAuthenticated || !currentUserId || !appearanceRowVersion || !appearanceEffective) return;
    applyRemoteSettings(appearanceEffective, appearanceOverrides, currentUserId);
  }, [
    appearanceEffective,
    appearanceOverrides,
    appearanceRowVersion,
    applyRemoteSettings,
    currentUserId,
    isAuthenticated,
  ]);

  // Persist SettingDrawer edits to the server appearance preference group
  useEffect(() => {
    if (!isAuthenticated || !currentUserId) {
      registerPersistence(null);
      return;
    }

    const userId = currentUserId;
    const gen = sessionGeneration;
    let active = true;
    let queue: Promise<void> = Promise.resolve();
    const isCurrent = () =>
      active && activeUserIdRef.current === userId && sessionGenRef.current === gen;

    const enqueue = (task: () => Promise<void>) => {
      queue = queue.then(task).catch(() => {
        if (!isCurrent()) return;
        void queryClient.invalidateQueries({ queryKey: [...profileKeys.preferences, userId] });
      });
    };

    registerPersistence({
      onPatch: (patch, next) => {
        const values = toPatchAppearancePayload(patch, next);
        if (Object.keys(values).length === 0) return;
        enqueue(async () => {
          if (!isCurrent()) return;
          const updated = await profileApi.patchPreferences(
            'appearance',
            {
              rowVersion: appearanceRowVersionRef.current,
              values,
            },
            { suppressUnauthorizedHandler: true, suppressGlobalError: true },
          );
          if (!isCurrent()) return;
          appearanceRowVersionRef.current = updated.rowVersion ?? null;
          queryClient.setQueryData<UserPreferencesDto | null>(
            [...profileKeys.preferences, userId],
            (prev) => (prev ? { ...prev, appearance: updated } : prev),
          );
        });
      },
      onReset: () => {
        enqueue(async () => {
          if (!isCurrent()) return;
          const updated = await profileApi.patchPreferences(
            'appearance',
            {
              rowVersion: appearanceRowVersionRef.current,
              resetToDefault: true,
            },
            { suppressUnauthorizedHandler: true, suppressGlobalError: true },
          );
          if (!isCurrent()) return;
          appearanceRowVersionRef.current = updated.rowVersion ?? null;
          queryClient.setQueryData<UserPreferencesDto | null>(
            [...profileKeys.preferences, userId],
            (prev) => (prev ? { ...prev, appearance: updated } : prev),
          );
        });
      },
    });

    return () => {
      active = false;
      registerPersistence(null);
    };
  }, [currentUserId, isAuthenticated, queryClient, registerPersistence, sessionGeneration]);

  const refetch = useCallback(async () => {
    await prefsQuery.refetch();
  }, [prefsQuery]);

  const tablePreferencesByKey = useMemo(() => {
    const effective = preferences?.tables?.effective;
    const map = new Map<string, TablePreference>();
    if (!effective) return map;
    for (const [tableKey, raw] of Object.entries(effective)) {
      if (!raw || typeof raw !== 'object') continue;
      const obj = raw as Record<string, unknown>;
      const rawWidths = obj.columnWidths;
      let columnWidths: Record<string, number> | undefined;
      if (rawWidths && typeof rawWidths === 'object' && !Array.isArray(rawWidths)) {
        const parsedWidths: Record<string, number> = {};
        for (const [colKey, val] of Object.entries(rawWidths as Record<string, unknown>)) {
          if (typeof val === 'number' && Number.isFinite(val)) {
            parsedWidths[colKey] = Math.min(2000, Math.max(48, Math.round(val)));
          }
        }
        columnWidths = parsedWidths;
      }
      map.set(tableKey, {
        density:
          obj.density === 'large' || obj.density === 'middle' || obj.density === 'small'
            ? obj.density
            : undefined,
        hiddenColumns: Array.isArray(obj.hiddenColumns)
          ? obj.hiddenColumns.filter((x): x is string => typeof x === 'string')
          : undefined,
        columnOrder: Array.isArray(obj.columnOrder)
          ? obj.columnOrder.filter((x): x is string => typeof x === 'string')
          : undefined,
        columnWidths,
      });
    }
    return map;
  }, [preferences?.tables?.effective]);

  const getTablePreference = useCallback(
    (tableKey: string): TablePreference => tablePreferencesByKey.get(tableKey) ?? EMPTY_TABLE_PREF,
    [tablePreferencesByKey],
  );

  const saveTablePreference = useCallback(
    (tableKey: string, pref: TablePreference | null) => {
      if (!isAuthenticated || !currentUserId) return;
      const userId = currentUserId;
      const gen = sessionGeneration;
      const writeSeq = ++tableWriteSeqRef.current;
      queryClient.setQueryData<UserPreferencesDto | null>(
        [...profileKeys.preferences, userId],
        (prev) => {
          if (!prev?.tables) return prev;
          const nextEffective = { ...prev.tables.effective };
          const nextOverrides = { ...prev.tables.overrides };
          if (pref === null) {
            delete nextEffective[tableKey];
            delete nextOverrides[tableKey];
          } else {
            nextEffective[tableKey] = pref;
            nextOverrides[tableKey] = pref;
          }
          return {
            ...prev,
            tables: { ...prev.tables, effective: nextEffective, overrides: nextOverrides },
          };
        },
      );

      tableQueueRef.current = tableQueueRef.current
        .then(async () => {
          if (activeUserIdRef.current !== userId || sessionGenRef.current !== gen) return;
          const updated = await profileApi.patchPreferences(
            'tables',
            {
              rowVersion: tablesRowVersionRef.current,
              values: { [tableKey]: pref },
            },
            { suppressUnauthorizedHandler: true, suppressGlobalError: true },
          );
          if (activeUserIdRef.current !== userId || sessionGenRef.current !== gen) return;
          tablesRowVersionRef.current = updated.rowVersion ?? null;
          if (writeSeq === tableWriteSeqRef.current) {
            queryClient.setQueryData<UserPreferencesDto | null>(
              [...profileKeys.preferences, userId],
              (prev) => (prev ? { ...prev, tables: updated } : prev),
            );
          }
        })
        .catch(() => {
          if (activeUserIdRef.current !== userId || sessionGenRef.current !== gen) return;
          void queryClient.invalidateQueries({ queryKey: [...profileKeys.preferences, userId] });
        });
    },
    [currentUserId, isAuthenticated, queryClient, sessionGeneration],
  );

  const saveHomePreference = useCallback(
    (patch: Partial<Record<'favorites' | 'cardOrder' | 'hiddenCards', string[] | null>>) => {
      if (!isAuthenticated || !currentUserId) return;
      const userId = currentUserId;
      const gen = sessionGeneration;
      const writeSeq = ++homeWriteSeqRef.current;
      queryClient.setQueryData<UserPreferencesDto | null>(
        [...profileKeys.preferences, userId],
        (prev) => {
          if (!prev?.home) return prev;
          const nextEffective = { ...prev.home.effective };
          const nextOverrides = { ...prev.home.overrides };
          for (const [k, v] of Object.entries(patch)) {
            if (v === null) {
              delete nextOverrides[k];
              nextEffective[k] = [];
            } else if (v !== undefined) {
              nextOverrides[k] = v;
              nextEffective[k] = v;
            }
          }
          return {
            ...prev,
            home: { ...prev.home, effective: nextEffective, overrides: nextOverrides },
          };
        },
      );

      homeQueueRef.current = homeQueueRef.current
        .then(async () => {
          if (activeUserIdRef.current !== userId || sessionGenRef.current !== gen) return;
          const updated = await profileApi.patchPreferences(
            'home',
            {
              rowVersion: homeRowVersionRef.current,
              values: patch,
            },
            { suppressUnauthorizedHandler: true, suppressGlobalError: true },
          );
          if (activeUserIdRef.current !== userId || sessionGenRef.current !== gen) return;
          homeRowVersionRef.current = updated.rowVersion ?? null;
          if (writeSeq === homeWriteSeqRef.current) {
            queryClient.setQueryData<UserPreferencesDto | null>(
              [...profileKeys.preferences, userId],
              (prev) => (prev ? { ...prev, home: updated } : prev),
            );
          }
        })
        .catch(() => {
          if (activeUserIdRef.current !== userId || sessionGenRef.current !== gen) return;
          void queryClient.invalidateQueries({ queryKey: [...profileKeys.preferences, userId] });
        });
    },
    [currentUserId, isAuthenticated, queryClient, sessionGeneration],
  );

  const switchLocale = useCallback(
    async (nextLocale: AppLocale) => {
      if (!isAuthenticated || !currentUserId) {
        onLocaleChange?.(nextLocale);
        return;
      }
      const userId = currentUserId;
      const gen = sessionGeneration;
      const updated = await profileApi.patchPreferences('locale', {
        rowVersion: localeRowVersionRef.current,
        values: { locale: nextLocale },
      });
      if (activeUserIdRef.current !== userId || sessionGenRef.current !== gen) return;
      localeRowVersionRef.current = updated.rowVersion ?? null;
      queryClient.setQueryData<UserPreferencesDto | null>(
        [...profileKeys.preferences, userId],
        (prev) => (prev ? { ...prev, locale: updated } : prev),
      );
    },
    [currentUserId, isAuthenticated, onLocaleChange, queryClient, sessionGeneration],
  );

  const value = useMemo<UserPreferencesContextValue>(
    () => ({
      preferences,
      displayConfig,
      homePreferences,
      isLoading: prefsQuery.isLoading,
      isError: prefsQuery.isError,
      error: prefsQuery.error ?? null,
      refetch,
      getTablePreference,
      saveTablePreference,
      saveHomePreference,
      switchLocale,
    }),
    [
      displayConfig,
      getTablePreference,
      homePreferences,
      preferences,
      prefsQuery.error,
      prefsQuery.isError,
      prefsQuery.isLoading,
      refetch,
      saveHomePreference,
      saveTablePreference,
      switchLocale,
    ],
  );

  return (
    <UserPreferencesContext.Provider value={value}>
      {children}
    </UserPreferencesContext.Provider>
  );
};

// eslint-disable-next-line react-refresh/only-export-components
export function useUserPreferences(): UserPreferencesContextValue {
  return useContext(UserPreferencesContext);
}

/**
 * Reactive display formatter bound to the active user's effective timezone, locale, and dateFormat.
 * Components calling this hook re-render automatically when site defaults or user preferences change.
 */
// eslint-disable-next-line react-refresh/only-export-components
export function useDisplayFormat() {
  const { displayConfig } = useUserPreferences();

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
