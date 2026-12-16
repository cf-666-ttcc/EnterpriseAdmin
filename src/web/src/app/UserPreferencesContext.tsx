import React, { createContext, useCallback, useContext, useEffect, useMemo, useRef } from 'react';
import dayjs from 'dayjs';
import 'dayjs/locale/zh-cn';
import 'dayjs/locale/en';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { useAuth } from './AuthContext';
import { useLayoutSettings } from './LayoutSettingsContext';
import type { LayoutPreferences } from './layoutSettings';
import { profileApi } from '@/features/profile/api';
import { profileKeys } from '@/features/profile/queryKeys';
import type { TablePreference, UserPreferencesDto } from '@/features/profile/types';
import {
  formatDateOnly as baseFormatDateOnly,
  formatDateTime as baseFormatDateTime,
  setDisplayFormatConfig,
  toUtcDateRange as baseToUtcDateRange,
  type DisplayFormatConfig,
} from '@/shared/format';

interface UserPreferencesContextValue {
  preferences: UserPreferencesDto | null;
  displayConfig: DisplayFormatConfig;
  isLoading: boolean;
  isError: boolean;
  error: unknown;
  refetch: () => Promise<void>;
  getTablePreference: (tableKey: string) => TablePreference;
  saveTablePreference: (tableKey: string, pref: TablePreference | null) => void;
}

const DEFAULT_DISPLAY: DisplayFormatConfig = {
  locale: 'zh-CN',
  timezone: 'Asia/Shanghai',
  dateFormat: 'YYYY-MM-DD',
};

const EMPTY_TABLE_PREF: TablePreference = {};

const UserPreferencesContext = createContext<UserPreferencesContextValue>({
  preferences: null,
  displayConfig: DEFAULT_DISPLAY,
  isLoading: false,
  isError: false,
  error: null,
  refetch: async () => {},
  getTablePreference: () => EMPTY_TABLE_PREF,
  saveTablePreference: () => {},
});

function toServerAppearancePayload(prefs: LayoutPreferences): Record<string, unknown> {
  return {
    navTheme: prefs.navTheme,
    colorPrimary: prefs.colorPrimary,
    layout: prefs.layout,
    contentWidth: prefs.contentWidth,
    fixedHeader: prefs.fixedHeader,
    fixSiderbar: prefs.fixSiderbar,
    siderMenuType: prefs.siderMenuType,
    splitMenus: prefs.splitMenus,
    footerRender: prefs.footerRender !== false,
    menuHeaderRender: prefs.menuHeaderRender !== false,
  };
}

export const UserPreferencesProvider: React.FC<{
  children: React.ReactNode;
  onLocaleChange?: (locale: 'zh-CN' | 'en-US') => void;
}> = ({ children, onLocaleChange }) => {
  const { status, user } = useAuth();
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
  const appearanceRowVersionRef = useRef<string | null>(null);
  const tablesRowVersionRef = useRef<string | null>(null);
  const tableQueueRef = useRef<Promise<void>>(Promise.resolve());
  const tableWriteSeqRef = useRef(0);

  useEffect(() => {
    activeUserIdRef.current = currentUserId;
    if (!currentUserId) {
      appearanceRowVersionRef.current = null;
      tablesRowVersionRef.current = null;
      tableQueueRef.current = Promise.resolve();
      tableWriteSeqRef.current += 1;
    }
  }, [currentUserId]);

  useEffect(() => {
    appearanceRowVersionRef.current = preferences?.appearance.rowVersion ?? null;
  }, [preferences?.appearance.rowVersion]);

  useEffect(() => {
    tablesRowVersionRef.current = preferences?.tables?.rowVersion ?? null;
  }, [preferences?.tables?.rowVersion]);

  const displayConfig = useMemo<DisplayFormatConfig>(() => {
    const eff = preferences?.locale.effective;
    return {
      locale: typeof eff?.locale === 'string' ? eff.locale : DEFAULT_DISPLAY.locale,
      timezone: typeof eff?.timezone === 'string' ? eff.timezone : DEFAULT_DISPLAY.timezone,
      dateFormat: typeof eff?.dateFormat === 'string' ? eff.dateFormat : DEFAULT_DISPLAY.dateFormat,
    };
  }, [preferences?.locale.effective]);

  // Synchronize shared formatter, dayjs locale, and root ConfigProvider locale
  useEffect(() => {
    if (!isAuthenticated) {
      setDisplayFormatConfig(null);
      dayjs.locale('zh-cn');
      onLocaleChange?.('zh-CN');
      return;
    }
    setDisplayFormatConfig(displayConfig);
    const nextLocale = displayConfig.locale === 'en-US' ? 'en-US' : 'zh-CN';
    dayjs.locale(nextLocale === 'en-US' ? 'en' : 'zh-cn');
    onLocaleChange?.(nextLocale);
  }, [displayConfig, isAuthenticated, onLocaleChange]);

  // Apply persisted server appearance preferences ONLY when the appearance group itself changes
  const appearanceRowVersion = preferences?.appearance.rowVersion;
  const appearanceEffective = preferences?.appearance.effective;
  useEffect(() => {
    if (!isAuthenticated || !appearanceRowVersion || !appearanceEffective) return;
    applyRemoteSettings(appearanceEffective);
  }, [appearanceEffective, appearanceRowVersion, applyRemoteSettings, isAuthenticated]);

  // Persist SettingDrawer edits to the server appearance preference group
  useEffect(() => {
    if (!isAuthenticated || !currentUserId) {
      registerPersistence(null);
      return;
    }

    const userId = currentUserId;
    let active = true;
    let queue: Promise<void> = Promise.resolve();
    const enqueue = (task: () => Promise<void>) => {
      queue = queue.then(task).catch(() => {
        if (!active || activeUserIdRef.current !== userId) return;
        // Refresh cached rowVersion if a concurrent edit conflicted
        void queryClient.invalidateQueries({ queryKey: [...profileKeys.preferences, userId] });
      });
    };

    registerPersistence({
      onPatch: (next) => {
        enqueue(async () => {
          if (!active || activeUserIdRef.current !== userId) return;
          const updated = await profileApi.patchPreferences(
            'appearance',
            {
              rowVersion: appearanceRowVersionRef.current,
              values: toServerAppearancePayload(next),
            },
            { suppressUnauthorizedHandler: true, suppressGlobalError: true },
          );
          if (!active || activeUserIdRef.current !== userId) return;
          appearanceRowVersionRef.current = updated.rowVersion ?? null;
          queryClient.setQueryData<UserPreferencesDto | null>(
            [...profileKeys.preferences, userId],
            (prev) => (prev ? { ...prev, appearance: updated } : prev),
          );
        });
      },
      onReset: () => {
        enqueue(async () => {
          if (!active || activeUserIdRef.current !== userId) return;
          const updated = await profileApi.patchPreferences(
            'appearance',
            {
              rowVersion: appearanceRowVersionRef.current,
              resetToDefault: true,
            },
            { suppressUnauthorizedHandler: true, suppressGlobalError: true },
          );
          if (!active || activeUserIdRef.current !== userId) return;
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
  }, [currentUserId, isAuthenticated, queryClient, registerPersistence]);

  const refetch = useCallback(async () => {
    await prefsQuery.refetch();
  }, [prefsQuery]);

  const getTablePreference = useCallback(
    (tableKey: string): TablePreference => {
      const raw = preferences?.tables?.effective?.[tableKey];
      if (!raw || typeof raw !== 'object') return EMPTY_TABLE_PREF;
      const obj = raw as Record<string, unknown>;
      return {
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
      };
    },
    [preferences?.tables?.effective],
  );

  const saveTablePreference = useCallback(
    (tableKey: string, pref: TablePreference | null) => {
      if (!isAuthenticated || !currentUserId) return;
      const userId = currentUserId;
      const writeSeq = ++tableWriteSeqRef.current;
      // Optimistically update cache so column visibility / density react immediately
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
          if (activeUserIdRef.current !== userId) return;
          const updated = await profileApi.patchPreferences(
            'tables',
            {
              rowVersion: tablesRowVersionRef.current,
              values: { [tableKey]: pref },
            },
            { suppressUnauthorizedHandler: true, suppressGlobalError: true },
          );
          if (activeUserIdRef.current !== userId) return;
          tablesRowVersionRef.current = updated.rowVersion ?? null;
          if (writeSeq === tableWriteSeqRef.current) {
            queryClient.setQueryData<UserPreferencesDto | null>(
              [...profileKeys.preferences, userId],
              (prev) => (prev ? { ...prev, tables: updated } : prev),
            );
          }
        })
        .catch(() => {
          if (activeUserIdRef.current !== userId) return;
          void queryClient.invalidateQueries({ queryKey: [...profileKeys.preferences, userId] });
        });
    },
    [currentUserId, isAuthenticated, queryClient],
  );

  const value = useMemo<UserPreferencesContextValue>(
    () => ({
      preferences,
      displayConfig,
      isLoading: prefsQuery.isLoading,
      isError: prefsQuery.isError,
      error: prefsQuery.error ?? null,
      refetch,
      getTablePreference,
      saveTablePreference,
    }),
    [displayConfig, getTablePreference, preferences, prefsQuery.error, prefsQuery.isError, prefsQuery.isLoading, refetch, saveTablePreference],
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
      toUtcDateRange: (startYmd?: string | null, endYmd?: string | null) =>
        baseToUtcDateRange(startYmd, endYmd, displayConfig.timezone),
    }),
    [displayConfig],
  );
}
