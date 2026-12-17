import React, { createContext, useCallback, useContext, useEffect, useMemo } from 'react';
import { resolveBuiltInMenuTitle, resolveBuiltInTitleFallback } from './menuDefaults';
import type { AppLocale, LocaleMessages, MessageParams } from './types';

export type { AppLocale, LocaleMessages, MessageParams } from './types';
export { BUILT_IN_MENU_LABELS, registerBuiltInMenuLabels } from './menuDefaults';

const zhModules = import.meta.glob<{ default: LocaleMessages }>('./locales/zh-CN/*.ts', {
  eager: true,
});
const enModules = import.meta.glob<{ default: LocaleMessages }>('./locales/en-US/*.ts', {
  eager: true,
});

function mergeBundles(modules: Record<string, { default: LocaleMessages }>): LocaleMessages {
  const merged: LocaleMessages = {};
  for (const mod of Object.values(modules)) {
    if (mod?.default) {
      Object.assign(merged, mod.default);
    }
  }
  return merged;
}

const CATALOG: Record<AppLocale, LocaleMessages> = {
  'zh-CN': mergeBundles(zhModules),
  'en-US': mergeBundles(enModules),
};

export function registerFeatureMessages(zh: LocaleMessages, en: LocaleMessages): void {
  Object.assign(CATALOG['zh-CN'], zh);
  Object.assign(CATALOG['en-US'], en);
}

export function hasTranslation(key: string): boolean {
  return Object.hasOwn(CATALOG[activeLocale], key);
}

const fieldMessages = new Map(
  Object.entries(CATALOG['zh-CN'])
    .filter(([key]) => key.startsWith('errors.field.'))
    .map(([key, message]) => [message, key]),
);

export function translateFieldMessage(message: string): string {
  const key = fieldMessages.get(message);
  return key ? translate(key) : message;
}

let activeLocale: AppLocale = 'zh-CN';
const warnedMissingKeys = new Set<string>();

export function normalizeLocale(raw: string | null | undefined): AppLocale {
  return raw === 'en-US' ? 'en-US' : 'zh-CN';
}

export function getActiveLocale(): AppLocale {
  return activeLocale;
}

export function setActiveLocale(locale: AppLocale): void {
  activeLocale = locale;
  if (typeof document !== 'undefined') {
    document.documentElement.lang = locale;
  }
  if (typeof window !== 'undefined') {
    (window as Window & { g_locale?: string }).g_locale = locale;
  }
}

function interpolate(template: string, params?: MessageParams): string {
  if (!params) return template;
  return template.replace(/\{(\w+)\}/g, (match, token: string) => {
    if (!(token in params)) return match;
    const value = params[token];
    return value === null || value === undefined ? '' : String(value);
  });
}

/**
 * Translates a message key using the active (or specified) locale.
 * Logs a warning once per missing (locale, key) pair and falls back to zh-CN.
 */
export function translate(
  key: string,
  params?: MessageParams,
  localeOverride?: AppLocale,
): string {
  const locale = localeOverride ?? activeLocale;
  const direct = CATALOG[locale][key];
  if (direct !== undefined) {
    return interpolate(direct, params);
  }
  const warnId = `${locale}:${key}`;
  if (!warnedMissingKeys.has(warnId)) {
    warnedMissingKeys.add(warnId);
    console.warn(`[i18n] Missing translation for locale="${locale}" key="${key}"`);
  }
  const fallback = CATALOG['zh-CN'][key] ?? key;
  return interpolate(fallback, params);
}

export function translateMenuTitle(
  code: string | null | undefined,
  dbTitle: string,
  localeOverride?: AppLocale,
): string {
  return resolveBuiltInMenuTitle(code, dbTitle, localeOverride ?? activeLocale);
}

export function translateBreadcrumbTitle(
  title: string,
  localeOverride?: AppLocale,
): string {
  return resolveBuiltInTitleFallback(title, localeOverride ?? activeLocale);
}

interface I18nContextValue {
  locale: AppLocale;
  t: (key: string, params?: MessageParams) => string;
  translateMenuTitle: (code: string | null | undefined, dbTitle: string) => string;
}

const I18nContext = createContext<I18nContextValue>({
  locale: 'zh-CN',
  t: (key, params) => translate(key, params, 'zh-CN'),
  translateMenuTitle: (code, dbTitle) => translateMenuTitle(code, dbTitle, 'zh-CN'),
});

export const I18nProvider: React.FC<{
  locale: AppLocale;
  children: React.ReactNode;
}> = ({ locale, children }) => {
  // Keep imperative module state in sync synchronously during render for child helpers
  setActiveLocale(locale);

  useEffect(() => {
    setActiveLocale(locale);
  }, [locale]);

  const t = useCallback(
    (key: string, params?: MessageParams) => translate(key, params, locale),
    [locale],
  );

  const translateMenu = useCallback(
    (code: string | null | undefined, dbTitle: string) => translateMenuTitle(code, dbTitle, locale),
    [locale],
  );

  const value = useMemo<I18nContextValue>(
    () => ({ locale, t, translateMenuTitle: translateMenu }),
    [locale, t, translateMenu],
  );

  return React.createElement(I18nContext.Provider, { value }, children);
};

export function useI18n(): I18nContextValue {
  return useContext(I18nContext);
}
