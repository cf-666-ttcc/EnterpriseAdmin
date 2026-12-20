import React, { createContext, useCallback, useContext, useEffect, useMemo, useState } from 'react';
import i18next, { type i18n as I18nInstance } from 'i18next';
import { I18nextProvider, initReactI18next } from 'react-i18next';
import { resolveBuiltInMenuTitle, resolveBuiltInTitleFallback } from './menuDefaults';
import type { AppLocale, LocaleMessages, MessageParams } from './types';

export type { AppLocale, LocaleMessages, MessageParams } from './types';
export { BUILT_IN_MENU_LABELS, registerBuiltInMenuLabels } from './menuDefaults';

const DEFAULT_NS = 'translation';

const zhModules = import.meta.glob<{ default: LocaleMessages }>('./locales/zh-CN/*.ts', {
  eager: true,
});
const enModules = import.meta.glob<{ default: LocaleMessages }>('./locales/en-US/*.ts');
// Vitest needs deterministic synchronous translations for component tests. Vite replaces
// MODE at build time, so the eager branch is removed from production bundles.
const enTestModules = import.meta.glob<{ default: LocaleMessages }>('./locales/en-US/*.ts', {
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

const zhInitial = mergeBundles(zhModules);
const enTestInitial = import.meta.env.MODE === 'test' ? mergeBundles(enTestModules) : undefined;

export const i18nInstance: I18nInstance = i18next.createInstance();

const loadedLocaleBundles = new Set<AppLocale>(['zh-CN']);
const localeLoadPromises = new Map<AppLocale, Promise<void>>();

void i18nInstance.use(initReactI18next).init({
  lng: 'zh-CN',
  fallbackLng: 'zh-CN',
  defaultNS: DEFAULT_NS,
  ns: [DEFAULT_NS],
  resources: {
    'zh-CN': { [DEFAULT_NS]: zhInitial },
    ...(enTestInitial ? { 'en-US': { [DEFAULT_NS]: enTestInitial } } : {}),
  },
  keySeparator: false,
  nsSeparator: false,
  initImmediate: false,
  interpolation: {
    prefix: '{',
    suffix: '}',
    escapeValue: false,
    skipOnVariables: false,
  },
  returnNull: false,
  returnEmptyString: false,
});

if (enTestInitial) loadedLocaleBundles.add('en-US');

const fieldMessages = new Map<string, string>();

function indexFieldMessages(zhBundle: LocaleMessages): void {
  for (const [key, message] of Object.entries(zhBundle)) {
    if (key.startsWith('errors.field.')) {
      fieldMessages.set(message, key);
    }
  }
}

indexFieldMessages(zhInitial);

let activeLocale: AppLocale = 'zh-CN';
const warnedMissingKeys = new Set<string>();

/** Loads the non-default locale only when it is needed by the active user. */
export function ensureLocaleLoaded(locale: AppLocale): Promise<void> {
  if (loadedLocaleBundles.has(locale)) return Promise.resolve();
  const existing = localeLoadPromises.get(locale);
  if (existing) return existing;

  const loaders = locale === 'en-US' ? Object.values(enModules) : [];
  const promise = Promise.all(loaders.map((load) => load())).then((modules) => {
    const bundle = mergeBundles(
      Object.fromEntries(modules.map((mod, index) => [`${locale}-${index}`, mod])),
    );
    i18nInstance.addResourceBundle(locale, DEFAULT_NS, bundle, true, true);
    loadedLocaleBundles.add(locale);
  });
  localeLoadPromises.set(locale, promise);
  return promise;
}

export function registerFeatureMessages(zh: LocaleMessages, en: LocaleMessages): void {
  i18nInstance.addResourceBundle('zh-CN', DEFAULT_NS, zh, true, true);
  i18nInstance.addResourceBundle('en-US', DEFAULT_NS, en, true, true);
  indexFieldMessages(zh);
}

export function hasTranslation(key: string): boolean {
  return i18nInstance.getResource(activeLocale, DEFAULT_NS, key) !== undefined;
}

export function translateFieldMessage(message: string): string {
  const key = fieldMessages.get(message);
  return key ? translate(key) : message;
}

export function normalizeLocale(raw: string | null | undefined): AppLocale {
  return raw === 'en-US' ? 'en-US' : 'zh-CN';
}

export function getActiveLocale(): AppLocale {
  return activeLocale;
}

export function setActiveLocale(locale: AppLocale): void {
  activeLocale = locale;
  void ensureLocaleLoaded(locale);
  if (i18nInstance.language !== locale) {
    void i18nInstance.changeLanguage(locale);
  }
  if (typeof document !== 'undefined') {
    document.documentElement.lang = locale;
  }
  if (typeof window !== 'undefined') {
    (window as Window & { g_locale?: string }).g_locale = locale;
  }
}

function normalizeParams(params?: MessageParams): Record<string, string | number> | undefined {
  if (!params) return undefined;
  const out: Record<string, string | number> = {};
  for (const [k, v] of Object.entries(params)) {
    out[k] = v === null || v === undefined ? '' : v;
  }
  return out;
}

/**
 * Translates a message key using the active (or specified) locale via i18next.
 * Logs a warning once per missing (locale, key) pair and falls back to zh-CN.
 */
export function translate(
  key: string,
  params?: MessageParams,
  localeOverride?: AppLocale,
): string {
  const locale = localeOverride ?? activeLocale;
  if (loadedLocaleBundles.has(locale) && i18nInstance.getResource(locale, DEFAULT_NS, key) === undefined) {
    const warnId = `${locale}:${key}`;
    if (!warnedMissingKeys.has(warnId)) {
      warnedMissingKeys.add(warnId);
      console.warn(`[i18n] Missing translation for locale="${locale}" key="${key}"`);
    }
  }
  const normalized = normalizeParams(params);
  return normalized
    ? i18nInstance.t(key, { lng: locale, replace: normalized })
    : i18nInstance.t(key, { lng: locale });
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
  resourceRevision: number;
  t: (key: string, params?: MessageParams) => string;
  translateMenuTitle: (code: string | null | undefined, dbTitle: string) => string;
}

const I18nContext = createContext<I18nContextValue>({
  locale: 'zh-CN',
  resourceRevision: 0,
  t: (key, params) => translate(key, params, 'zh-CN'),
  translateMenuTitle: (code, dbTitle) => translateMenuTitle(code, dbTitle, 'zh-CN'),
});

export const I18nProvider: React.FC<{
  locale: AppLocale;
  children: React.ReactNode;
}> = ({ locale, children }) => {
  const [resourceRevision, bumpLocaleVersion] = useState(0);

  useEffect(() => {
    setActiveLocale(locale);
    let active = true;
    void ensureLocaleLoaded(locale).then(() => {
      if (active) bumpLocaleVersion((version) => version + 1);
    });
    return () => {
      active = false;
    };
  }, [locale]);

  const translationContext = useMemo(
    () => ({ locale, resourceRevision }),
    [locale, resourceRevision],
  );
  const t = useCallback(
    (key: string, params?: MessageParams) => translate(key, params, translationContext.locale),
    [translationContext],
  );

  const translateMenu = useCallback(
    (code: string | null | undefined, dbTitle: string) =>
      translateMenuTitle(code, dbTitle, translationContext.locale),
    [translationContext],
  );

  const value = useMemo<I18nContextValue>(
    () => ({ locale, resourceRevision, t, translateMenuTitle: translateMenu }),
    [locale, resourceRevision, t, translateMenu],
  );

  return React.createElement(
    I18nextProvider,
    { i18n: i18nInstance },
    React.createElement(I18nContext.Provider, { value }, children),
  );
};

export function useI18n(): I18nContextValue {
  return useContext(I18nContext);
}
