import type { CurrencyCode } from '@/api/types';
import { translate } from '@/shared/i18n';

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
  try {
    return new Intl.NumberFormat(targetLocale, intlOptions).format(num);
  } catch {
    return new Intl.NumberFormat(DEFAULT_DISPLAY_CONFIG.locale, intlOptions).format(num);
  }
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
  let groupSep = ',';
  let decimalSep = '.';
  try {
    const parts = new Intl.NumberFormat(targetLocale).formatToParts(1234.5);
    groupSep = parts.find((p) => p.type === 'group')?.value ?? ',';
    decimalSep = parts.find((p) => p.type === 'decimal')?.value ?? '.';
  } catch {
    // Keep standard separators on unsupported locale
  }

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

/**
 * Formats a UTC ISO timestamp in the effective timezone (user override -> site default -> Asia/Shanghai).
 * Never silently falls back to the browser's local timezone when an effective timezone is configured.
 * Treats empty values and .NET DateTime.MinValue ('0001-01-01...') as '-'.
 */
const dateTimeFormatterCache = new Map<string, Intl.DateTimeFormat>();

function getDateTimeFormatter(timezone: string): Intl.DateTimeFormat {
  const cached = dateTimeFormatterCache.get(timezone);
  if (cached) return cached;

  try {
    const formatter = new Intl.DateTimeFormat('en-CA', {
      timeZone: timezone,
      year: 'numeric',
      month: '2-digit',
      day: '2-digit',
      hour: '2-digit',
      minute: '2-digit',
      second: '2-digit',
      hourCycle: 'h23',
    });
    dateTimeFormatterCache.set(timezone, formatter);
    return formatter;
  } catch {
    const fallback = dateTimeFormatterCache.get(DEFAULT_DISPLAY_CONFIG.timezone);
    if (fallback) return fallback;
    const formatter = new Intl.DateTimeFormat('en-CA', {
      timeZone: DEFAULT_DISPLAY_CONFIG.timezone,
      year: 'numeric',
      month: '2-digit',
      day: '2-digit',
      hour: '2-digit',
      minute: '2-digit',
      second: '2-digit',
      hourCycle: 'h23',
    });
    dateTimeFormatterCache.set(DEFAULT_DISPLAY_CONFIG.timezone, formatter);
    return formatter;
  }
}

export function formatDateTime(
  utcIso: string | null | undefined,
  pattern?: string,
  options?: { timezone?: string; dateFormat?: string },
): string {
  if (!utcIso || utcIso.startsWith('0001-01-01')) return '-';
  const date = new Date(utcIso);
  if (Number.isNaN(date.getTime())) return utcIso;

  const timezone = options?.timezone || activeDisplayConfig.timezone;
  const dateFormat = options?.dateFormat || activeDisplayConfig.dateFormat;

  const formatter = getDateTimeFormatter(timezone);

  const parts: Record<string, string> = {};
  for (const part of formatter.formatToParts(date)) {
    if (part.type !== 'literal') {
      parts[part.type] = part.value;
    }
  }

  const year = parts.year ?? '0000';
  const month = parts.month ?? '01';
  const day = parts.day ?? '01';
  const hour = parts.hour === '24' ? '00' : (parts.hour ?? '00');
  const minute = parts.minute ?? '00';
  const second = parts.second ?? '00';

  if (!pattern) {
    return `${formatDateSegment(year, month, day, dateFormat)} ${hour}:${minute}:${second}`;
  }

  return pattern
    .replace('YYYY', year)
    .replace('MM', month)
    .replace('DD', day)
    .replace('HH', hour)
    .replace('mm', minute)
    .replace('ss', second);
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

function getTimezoneParts(utcDate: Date, timezone: string): {
  year: number;
  month: number;
  day: number;
  hour: number;
  minute: number;
  second: number;
} {
  const formatter = getDateTimeFormatter(timezone);
  const parts: Record<string, string> = {};
  for (const part of formatter.formatToParts(utcDate)) {
    if (part.type !== 'literal') parts[part.type] = part.value;
  }
  return {
    year: Number(parts.year),
    month: Number(parts.month),
    day: Number(parts.day),
    hour: parts.hour === '24' ? 0 : Number(parts.hour ?? 0),
    minute: Number(parts.minute ?? 0),
    second: Number(parts.second ?? 0),
  };
}

function getTimezoneOffsetMs(utcDate: Date, timezone: string): number {
  const p = getTimezoneParts(utcDate, timezone);
  const asUtc = Date.UTC(p.year, p.month - 1, p.day, p.hour, p.minute, p.second);
  return asUtc - utcDate.getTime();
}

function localMidnightToUtcIso(ymd: string, timezone: string, addDays = 0): string | undefined {
  const match = /^(\d{4})-(\d{2})-(\d{2})$/.exec(ymd.trim());
  if (!match) return undefined;
  const year = Number(match[1]);
  const month = Number(match[2]);
  const day = Number(match[3]);
  // Reject overflowed calendar dates such as 2026-02-31
  const probe = new Date(Date.UTC(year, month - 1, day));
  if (
    probe.getUTCFullYear() !== year
    || probe.getUTCMonth() !== month - 1
    || probe.getUTCDate() !== day
  ) {
    return undefined;
  }

  const targetDate = new Date(Date.UTC(year, month - 1, day + addDays, 0, 0, 0));
  const targetYear = targetDate.getUTCFullYear();
  const targetMonth = targetDate.getUTCMonth() + 1;
  const targetDay = targetDate.getUTCDate();
  const guessMs = targetDate.getTime();

  const offset1 = getTimezoneOffsetMs(new Date(guessMs), timezone);
  const adjustedMs = guessMs - offset1;
  const offset2 = getTimezoneOffsetMs(new Date(adjustedMs), timezone);
  if (offset2 === offset1) {
    return new Date(adjustedMs).toISOString();
  }

  const candidateMs = guessMs - offset2;
  const candidateLocal = getTimezoneParts(new Date(candidateMs), timezone);
  // On spring-forward midnight DST transitions (00:00 skipped to 01:00), keep the first valid instant of the target day
  if (
    candidateLocal.year !== targetYear
    || candidateLocal.month !== targetMonth
    || candidateLocal.day !== targetDay
  ) {
    return new Date(adjustedMs).toISOString();
  }
  return new Date(candidateMs).toISOString();
}

/**
 * Converts local calendar date bounds [startYmd, endYmd] in the active (or specified) timezone
 * into a half-open UTC interval [fromUtc, toUtc), where start is 00:00:00 inclusive and end is next day 00:00:00 exclusive.
 */
export function toUtcDateRange(
  startYmd?: string | null,
  endYmd?: string | null,
  timezone?: string,
): { fromUtc?: string; toUtc?: string } {
  const tz = timezone || activeDisplayConfig.timezone;
  return {
    fromUtc: startYmd ? localMidnightToUtcIso(startYmd, tz, 0) : undefined,
    toUtc: endYmd ? localMidnightToUtcIso(endYmd, tz, 1) : undefined,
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
