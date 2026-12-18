import { afterEach, describe, expect, it } from 'vitest';
import {
  formatCurrency,
  formatDateOnly,
  formatDateTime,
  isValidDecimalAmount,
  setDisplayFormatConfig,
  toUtcDateRange,
  utcIsoToZonedWallTime,
  zonedWallTimeToUtcIso,
} from '@/shared/utils/format';
import {
  utcIsoToZonedWallTime as scheduleUtcToWall,
  zonedWallTimeToUtcIso as scheduleWallToUtc,
} from '@/features/schedules/utils/timezoneUtils';

describe('shared/format (dayjs utc + timezone)', () => {
  afterEach(() => {
    setDisplayFormatConfig(null);
  });

  it('formats UTC timestamps in the requested IANA timezone and dateFormat', () => {
    expect(
      formatDateTime('2026-07-15T00:30:00Z', undefined, {
        timezone: 'Asia/Shanghai',
        dateFormat: 'YYYY-MM-DD',
      }),
    ).toBe('2026-07-15 08:30:00');

    expect(
      formatDateTime('2026-07-15T00:30:00Z', undefined, {
        timezone: 'America/New_York',
        dateFormat: 'MM/DD/YYYY',
      }),
    ).toBe('07/14/2026 20:30:00');
  });

  it('treats empty values and .NET DateTime.MinValue as dash', () => {
    expect(formatDateTime(null)).toBe('-');
    expect(formatDateTime(undefined)).toBe('-');
    expect(formatDateTime('0001-01-01T00:00:00Z')).toBe('-');
    expect(formatDateOnly(null)).toBe('-');
    expect(formatDateOnly('2026-12-17', 'YYYY/MM/DD')).toBe('2026/12/17');
  });

  it('falls back safely when given an invalid timezone', () => {
    expect(
      formatDateTime('2026-07-15T00:30:00Z', undefined, {
        timezone: 'Invalid/Zone_Name',
        dateFormat: 'YYYY-MM-DD',
      }),
    ).toBe('2026-07-15 08:30:00');
  });

  it('converts local wall-clock date range to half-open UTC interval across DST transition', () => {
    // America/New_York springs forward on 2026-03-08 (UTC-5 -> UTC-4), so 2026-03-08 is a 23-hour day.
    const range = toUtcDateRange('2026-03-08', '2026-03-08', 'America/New_York');
    expect(range.fromUtc).toBe('2026-03-08T05:00:00.000Z');
    expect(range.toUtc).toBe('2026-03-09T04:00:00.000Z');
  });

  it('round-trips zoned wall-clock timestamps and re-exports identical helpers for schedules', () => {
    expect(scheduleWallToUtc).toBe(zonedWallTimeToUtcIso);
    expect(scheduleUtcToWall).toBe(utcIsoToZonedWallTime);

    const utc = zonedWallTimeToUtcIso('2026-07-15 09:30:00', 'America/New_York');
    expect(utc).toBe('2026-07-15T13:30:00.000Z');
    expect(utcIsoToZonedWallTime(utc, 'America/New_York')).toBe('2026-07-15 09:30:00');

    expect(zonedWallTimeToUtcIso('2026-02-30 10:00:00', 'UTC')).toBeNull();
    expect(zonedWallTimeToUtcIso('not-a-date', 'UTC')).toBeNull();
    expect(zonedWallTimeToUtcIso('2026-07-15 09:30:00', 'Invalid/Zone')).toBeNull();
    expect(utcIsoToZonedWallTime('0001-01-01T00:00:00Z', 'UTC')).toBeNull();
  });

  it('formats decimal currency strings without floating-point drift and validates bounds', () => {
    expect(formatCurrency('0012345.6', 'CNY', { locale: 'en-US' })).toBe('¥12,345.60');
    expect(formatCurrency('99999999.99', 'USD', { locale: 'en-US' })).toBe('$99,999,999.99');
    expect(isValidDecimalAmount('0.01')).toBe(true);
    expect(isValidDecimalAmount('100000000.00')).toBe(true);
    expect(isValidDecimalAmount('100000000.01')).toBe(false);
    expect(isValidDecimalAmount('0')).toBe(false);
    expect(isValidDecimalAmount('12.345')).toBe(false);
  });
});
