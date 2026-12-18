import dayjs from 'dayjs';
import customParseFormat from 'dayjs/plugin/customParseFormat';
import timezone from 'dayjs/plugin/timezone';
import utc from 'dayjs/plugin/utc';
import type { CurrencyCode } from '@/api/types';
import { translate } from '@/shared/i18n';

dayjs.extend(utc);
dayjs.extend(timezone);
dayjs.extend(customParseFormat);

export interface DisplayFormatConfig {
  locale: string;
  timezone: string;
  dateFormat: string;
}

const DEFAULT_DISPLAY_CONFIG: DisplayFormatConfig = {
  locale: 'zh-CN',
  timezone: 'Asia/Shanghai',
  dateFormat: 'YYYY-MM-DD',
};

let activeDisplayConfig: DisplayFormatConfig = { ...DEFAULT_DISPLAY_CONFIG };

export function setDisplayFormatConfig(next: Partial<DisplayFormatConfig> | null): void {
  if (!next) {
    activeDisplayConfig = { ...DEFAULT_DISPLAY_CONFIG };
    return;
  }
  activeDisplayConfig = {
    locale: next.locale || DEFAULT_DISPLAY_CONFIG.locale,
    timezone: next.timezone || DEFAULT_DISPLAY_CONFIG.timezone,
    dateFormat: next.dateFormat || DEFAULT_DISPLAY_CONFIG.dateFormat,
  };
}

export function getDisplayFormatConfig(): DisplayFormatConfig {
  return { ...activeDisplayConfig };
}

export function getLocaleOptions(t: (key: string) => string) {
  return [
    { value: 'zh-CN', label: t('common.localeZhCN') },
    { value: 'en-US', label: t('common.localeEnUS') },
  ];
}

export function getTimezoneOptions(t: (key: string) => string) {
  return [
    { value: 'Asia/Shanghai', label: t('common.timezone.Shanghai') },
    { value: 'UTC', label: t('common.timezone.UTC') },
    { value: 'Asia/Tokyo', label: t('common.timezone.Tokyo') },
    { value: 'Asia/Singapore', label: t('common.timezone.Singapore') },
    { value: 'Europe/London', label: t('common.timezone.London') },
    { value: 'America/New_York', label: t('common.timezone.New_York') },
    { value: 'America/Los_Angeles', label: t('common.timezone.Los_Angeles') },
  ];
}

export const DATE_FORMAT_OPTIONS = [
  { value: 'YYYY-MM-DD', label: 'YYYY-MM-DD (2026-12-15)' },
  { value: 'YYYY/MM/DD', label: 'YYYY/MM/DD (2026/12/15)' },
  { value: 'MM/DD/YYYY', label: 'MM/DD/YYYY (12/15/2026)' },
];

const CURRENCY_SYMBOL_MAP: Record<CurrencyCode, string> = { CNY: '¥', USD: '$', EUR: '€' };

export function getCurrencyOptions(t: (key: string) => string) {
  return (Object.keys(CURRENCY_SYMBOL_MAP) as CurrencyCode[]).map((value) => ({
    value,
    label: t(`common.currency.${value}`),
    symbol: CURRENCY_SYMBOL_MAP[value],
  }));
}

const numberFormatterCache = new Map<string, Intl.NumberFormat>();
const currencySeparatorCache = new Map<string, { groupSep: string; decimalSep: string }>();
const safeTimezoneCache = new Map<string, string>();
const dateTimePartsFormatterCache = new Map<string, Intl.DateTimeFormat>();

function getCachedNumberFormatter(
  targetLocale: string,
  intlOptions?: Intl.NumberFormatOptions,
): Intl.NumberFormat {
  const hasOptions = intlOptions && Object.keys(intlOptions).length > 0;
  const cacheKey = hasOptions ? `${targetLocale}|${JSON.stringify(intlOptions)}` : targetLocale;
  const cached = numberFormatterCache.get(cacheKey);
  if (cached) return cached;

  let formatter: Intl.NumberFormat;
  try {
    formatter = new Intl.NumberFormat(targetLocale, intlOptions);
  } catch {
    formatter = new Intl.NumberFormat(DEFAULT_DISPLAY_CONFIG.locale, intlOptions);
  }
  if (numberFormatterCache.size >= 64) {
    numberFormatterCache.clear();
  }
  numberFormatterCache.set(cacheKey, formatter);
  return formatter;
}

function getCurrencySeparators(targetLocale: string): { groupSep: string; decimalSep: string } {
  const cached = currencySeparatorCache.get(targetLocale);
  if (cached) return cached;
  let groupSep = ',';
  let decimalSep = '.';
  try {
    const parts = new Intl.NumberFormat(targetLocale).formatToParts(1234.5);
    groupSep = parts.find((p) => p.type === 'group')?.value ?? ',';
    decimalSep = parts.find((p) => p.type === 'decimal')?.value ?? '.';
  } catch {
    // Keep standard separators on unsupported locale
  }
  const result = { groupSep, decimalSep };
  currencySeparatorCache.set(targetLocale, result);
  return result;
}

function getDateTimePartsFormatter(tz: string): Intl.DateTimeFormat {
  const cached = dateTimePartsFormatterCache.get(tz);
  if (cached) return cached;
  const formatter = new Intl.DateTimeFormat('en-US', {
    timeZone: tz,
    year: 'numeric',
    month: '2-digit',
    day: '2-digit',
    hour: '2-digit',
    minute: '2-digit',
    second: '2-digit',
    hourCycle: 'h23',
  });
  if (dateTimePartsFormatterCache.size >= 32) {
    dateTimePartsFormatterCache.clear();
  }
  dateTimePartsFormatterCache.set(tz, formatter);
  return formatter;
}

function formatZonedParts(
  date: Date,
  tz: string,
  dateFormat: string,
): string {
  const parts = getDateTimePartsFormatter(tz).formatToParts(date);
  let year = '';
  let month = '';
  let day = '';
  let hour = '';
  let minute = '';
  let second = '';
  for (const part of parts) {
    switch (part.type) {
      case 'year':
        year = part.value;
        break;
      case 'month':
        month = part.value;
        break;
      case 'day':
        day = part.value;
        break;
      case 'hour':
        hour = part.value === '24' ? '00' : part.value;
        break;
      case 'minute':
        minute = part.value;
        break;
      case 'second':
        second = part.value;
        break;
    }
  }
  return `${formatDateSegment(year, month, day, dateFormat)} ${hour}:${minute}:${second}`;
}

/**
 * Formats a numeric value using the effective display locale (never silently ignoring app locale).
 */
export function formatNumber(
  value: number | string | null | undefined,
  options?: Intl.NumberFormatOptions & { locale?: string },
): string {
  if (value === null || value === undefined || value === '') return '-';
  const num = typeof value === 'number' ? value : Number(value);
  if (!Number.isFinite(num)) return String(value);
  const { locale, ...intlOptions } = options ?? {};
  const targetLocale = locale || activeDisplayConfig.locale;
  return getCachedNumberFormatter(targetLocale, intlOptions).format(num);
}

/**
 * Formats a decimal string amount without floating-point arithmetic.
 * Strips leading zeros cleanly and preserves 2 decimal digits with locale-aware grouping/decimal separators.
 */
export function formatCurrency(
  amount: string | null | undefined,
  currency: CurrencyCode = 'CNY',
  options?: { locale?: string },
): string {
  const symbol = CURRENCY_SYMBOL_MAP[currency] ?? `${currency} `;
  const targetLocale = options?.locale || activeDisplayConfig.locale;
  const { groupSep, decimalSep } = getCurrencySeparators(targetLocale);

  if (!amount) {
    return `${symbol}0${decimalSep}00`;
  }
  const trimmed = amount.trim();
  const match = /^(-?)(\d+)(?:\.(\d+))?$/.exec(trimmed);
  if (!match) {
    return `${symbol}${trimmed}`;
  }
  const sign = match[1] ?? '';
  const normalizedInt = (match[2] ?? '0').replace(/^0+(?=\d)/, '');
  const intPart = normalizedInt.replace(/\B(?=(\d{3})+(?!\d))/g, groupSep);
  const fracRaw = match[3] ?? '';
  const fracPart = fracRaw.padEnd(2, '0').slice(0, 2);
  return `${sign}${symbol}${intPart}${decimalSep}${fracPart}`;
}

function formatDateSegment(year: string, month: string, day: string, dateFormat: string): string {
  switch (dateFormat) {
    case 'YYYY/MM/DD':
      return `${year}/${month}/${day}`;
    case 'MM/DD/YYYY':
      return `${month}/${day}/${year}`;
    default:
      return `${year}-${month}-${day}`;
  }
}

function resolveSafeTimezone(tz: string): string {
  const cached = safeTimezoneCache.get(tz);
  if (cached) return cached;
  let resolved: string;
  try {
    getDateTimePartsFormatter(tz);
    resolved = tz;
  } catch {
    resolved = DEFAULT_DISPLAY_CONFIG.timezone;
  }
  if (safeTimezoneCache.size >= 64) {
    safeTimezoneCache.clear();
  }
  safeTimezoneCache.set(tz, resolved);
  return resolved;
}

/**
 * Formats a UTC ISO timestamp in the effective timezone (user override -> site default -> Asia/Shanghai).
 * Treats empty values and .NET DateTime.MinValue ('0001-01-01...') as '-'.
 */
export function formatDateTime(
  utcIso: string | null | undefined,
  pattern?: string,
  options?: { timezone?: string; dateFormat?: string },
): string {
  if (!utcIso || utcIso.startsWith('0001-01-01')) return '-';
  const tz = resolveSafeTimezone(options?.timezone || activeDisplayConfig.timezone);
  const dateFormat = options?.dateFormat || activeDisplayConfig.dateFormat;

  if (!pattern) {
    const ms = Date.parse(utcIso);
    if (!Number.isNaN(ms)) {
      return formatZonedParts(new Date(ms), tz, dateFormat);
    }
  }

  const parsed = dayjs(utcIso);
  if (!parsed.isValid()) return utcIso;
  if (!pattern) {
    return formatZonedParts(parsed.toDate(), tz, dateFormat);
  }
  return parsed.tz(tz).format(pattern);
}

/**
 * Formats a pure calendar date (YYYY-MM-DD) without any timezone conversion.
 */
export function formatDateOnly(ymd: string | null | undefined, dateFormat?: string): string {
  if (!ymd) return '-';
  const match = /^(\d{4})-(\d{2})-(\d{2})/.exec(ymd.trim());
  if (!match) return ymd;
  return formatDateSegment(match[1]!, match[2]!, match[3]!, dateFormat || activeDisplayConfig.dateFormat);
}

/**
 * Converts a local wall-clock timestamp `YYYY-MM-DD HH:mm[:ss]` in the specified IANA timezone
 * to a UTC ISO string, completely independent of the browser's host timezone.
 * Returns null if the format, calendar date, or timezone is invalid.
 */
export function zonedWallTimeToUtcIso(wallTime: string, tz: string): string | null {
  const match = /^(\d{4})-(\d{2})-(\d{2})[ T](\d{2}):(\d{2})(?::(\d{2}))?$/.exec(wallTime.trim());
  if (!match) return null;
  const normalized = `${match[1]}-${match[2]}-${match[3]} ${match[4]}:${match[5]}:${match[6] ?? '00'}`;
  if (!dayjs.utc(normalized, 'YYYY-MM-DD HH:mm:ss', true).isValid()) {
    return null;
  }
  try {
    const zoned = dayjs.tz(normalized, tz);
    return zoned.isValid() ? zoned.utc().toISOString() : null;
  } catch {
    return null;
  }
}

/**
 * Formats a UTC ISO timestamp as wall-clock `YYYY-MM-DD HH:mm:ss` in an explicit IANA timezone.
 */
export function utcIsoToZonedWallTime(utcIso: string | null | undefined, tz: string): string | null {
  if (!utcIso || utcIso.startsWith('0001-01-01')) return null;
  const ms = Date.parse(utcIso);
  const date = Number.isNaN(ms) ? (() => {
    const parsed = dayjs(utcIso);
    return parsed.isValid() ? parsed.toDate() : null;
  })() : new Date(ms);
  if (!date) return null;
  try {
    return formatZonedParts(date, tz, 'YYYY-MM-DD');
  } catch {
    return null;
  }
}

function localMidnightToUtcIso(ymd: string, tz: string, addDays = 0): string | undefined {
  const trimmed = ymd.trim();
  const parsedDay = dayjs.utc(trimmed, 'YYYY-MM-DD', true);
  if (!parsedDay.isValid()) return undefined;
  const targetYmd = addDays === 0 ? trimmed : parsedDay.add(addDays, 'day').format('YYYY-MM-DD');
  const safeTz = resolveSafeTimezone(tz);
  try {
    const zoned = dayjs.tz(`${targetYmd} 00:00:00`, safeTz);
    return zoned.isValid() ? zoned.utc().toISOString() : undefined;
  } catch {
    return undefined;
  }
}

/**
 * Converts local calendar date bounds [startYmd, endYmd] in the active (or specified) timezone
 * into a half-open UTC interval [fromUtc, toUtc), where start is 00:00:00 inclusive and end is next day 00:00:00 exclusive.
 */
export function toUtcDateRange(
  startYmd?: string | null,
  endYmd?: string | null,
  tz?: string,
): { fromUtc?: string; toUtc?: string } {
  const effectiveTz = tz || activeDisplayConfig.timezone;
  return {
    fromUtc: startYmd ? localMidnightToUtcIso(startYmd, effectiveTz, 0) : undefined,
    toUtc: endYmd ? localMidnightToUtcIso(endYmd, effectiveTz, 1) : undefined,
  };
}

export function formatFileSize(bytes: number): string {
  if (bytes < 1024) return `${bytes} B`;
  if (bytes < 1024 * 1024) return `${(bytes / 1024).toFixed(1)} KB`;
  if (bytes < 1024 * 1024 * 1024) return `${(bytes / (1024 * 1024)).toFixed(2)} MB`;
  return `${(bytes / (1024 * 1024 * 1024)).toFixed(2)} GB`;
}

const MAX_AMOUNT_CENTS = 100_000_000_00n;

/**
 * Validates positive decimal amount string with up to 2 decimal places (max 100,000,000.00, aligned with backend MoneyValidator).
 */
export function isValidDecimalAmount(value: string): boolean {
  const trimmed = value.trim();
  if (!/^\d+(\.\d{1,2})?$/.test(trimmed)) {
    return false;
  }
  const parts = trimmed.split('.');
  const intPart = parts[0] ?? '0';
  const fracPart = (parts[1] ?? '').padEnd(2, '0');
  if (intPart.length > 9) {
    return false;
  }
  const cents = BigInt(intPart) * 100n + BigInt(fracPart);
  return cents > 0n && cents <= MAX_AMOUNT_CENTS;
}

/**
 * Client-side password policy check aligned with backend ASP.NET Core Identity rules:
 * at least 8 characters containing uppercase, lowercase, and a digit.
 */
export function validatePasswordComplexity(value: string | undefined): Promise<void> {
  if (!value) return Promise.resolve();
  if (value.length < 8) {
    return Promise.reject(new Error(translate('errors.passwordMinLength')));
  }
  if (!/[a-z]/.test(value) || !/[A-Z]/.test(value) || !/\d/.test(value)) {
    return Promise.reject(new Error(translate('errors.passwordComplexity')));
  }
  return Promise.resolve();
}
