import dayjs from 'dayjs';
import type { CurrencyCode, ExpenseStatus } from '@/api/types';

export const CURRENCY_OPTIONS: { label: string; value: CurrencyCode; symbol: string }[] = [
  { label: '人民币 (CNY)', value: 'CNY', symbol: '¥' },
  { label: '美元 (USD)', value: 'USD', symbol: '$' },
  { label: '欧元 (EUR)', value: 'EUR', symbol: '€' },
];

export const EXPENSE_STATUS_OPTIONS: { label: string; value: ExpenseStatus }[] = [
  { label: '草稿', value: 'Draft' },
  { label: '待审批', value: 'PendingApproval' },
  { label: '已通过', value: 'Approved' },
  { label: '已驳回', value: 'Rejected' },
  { label: '已撤回', value: 'Withdrawn' },
];

const CURRENCY_SYMBOL_MAP = Object.fromEntries(
  CURRENCY_OPTIONS.map((opt) => [opt.value, opt.symbol]),
) as Record<CurrencyCode, string>;

/**
 * Formats a decimal string amount without floating-point arithmetic.
 * Strips leading zeros cleanly and preserves 2 decimal digits.
 */
export function formatCurrency(amount: string | null | undefined, currency: CurrencyCode = 'CNY'): string {
  const symbol = CURRENCY_SYMBOL_MAP[currency] ?? `${currency} `;
  if (!amount) {
    return `${symbol}0.00`;
  }
  const trimmed = amount.trim();
  const match = /^(-?)(\d+)(?:\.(\d+))?$/.exec(trimmed);
  if (!match) {
    return `${symbol}${trimmed}`;
  }
  const sign = match[1] ?? '';
  const normalizedInt = (match[2] ?? '0').replace(/^0+(?=\d)/, '');
  const intPart = normalizedInt.replace(/\B(?=(\d{3})+(?!\d))/g, ',');
  const fracRaw = match[3] ?? '';
  const fracPart = fracRaw.padEnd(2, '0').slice(0, 2);
  return `${sign}${symbol}${intPart}.${fracPart}`;
}

/**
 * Formats a UTC ISO timestamp in the browser's local timezone.
 * Treats empty values and .NET DateTime.MinValue ('0001-01-01...') as '-'.
 */
export function formatDateTime(utcIso: string | null | undefined, pattern = 'YYYY-MM-DD HH:mm:ss'): string {
  if (!utcIso || utcIso.startsWith('0001-01-01')) return '-';
  const parsed = dayjs(utcIso);
  return parsed.isValid() ? parsed.format(pattern) : utcIso;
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
    return Promise.reject(new Error('密码长度至少为 8 位'));
  }
  if (!/[a-z]/.test(value) || !/[A-Z]/.test(value) || !/\d/.test(value)) {
    return Promise.reject(new Error('密码必须同时包含大写字母、小写字母和数字'));
  }
  return Promise.resolve();
}
