/**
 * Timezone conversion utilities that interpret wall-clock date/time strings in an explicit IANA timezone,
 * completely independent of the browser's host timezone.
 */

const partsFormatterCache = new Map<string, Intl.DateTimeFormat>();

function getPartsFormatter(timezone: string): Intl.DateTimeFormat {
  const cached = partsFormatterCache.get(timezone);
  if (cached) return cached;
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
  partsFormatterCache.set(timezone, formatter);
  return formatter;
}

function getZonedParts(utcDate: Date, timezone: string) {
  const formatter = getPartsFormatter(timezone);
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

function getOffsetMs(utcDate: Date, timezone: string): number {
  const p = getZonedParts(utcDate, timezone);
  const asUtc = Date.UTC(p.year, p.month - 1, p.day, p.hour, p.minute, p.second);
  return asUtc - utcDate.getTime();
}

/**
 * Converts a local wall-clock timestamp `YYYY-MM-DD HH:mm[:ss]` in the specified IANA timezone to a UTC ISO string.
 * Returns null if the format or timezone is invalid.
 */
export function zonedWallTimeToUtcIso(wallTime: string, timezone: string): string | null {
  const match = /^(\d{4})-(\d{2})-(\d{2})[ T](\d{2}):(\d{2})(?::(\d{2}))?$/.exec(wallTime.trim());
  if (!match) return null;
  const year = Number(match[1]);
  const month = Number(match[2]);
  const day = Number(match[3]);
  const hour = Number(match[4]);
  const minute = Number(match[5]);
  const second = Number(match[6] ?? 0);

  try {
    const targetUtcGuess = Date.UTC(year, month - 1, day, hour, minute, second);
    const offset1 = getOffsetMs(new Date(targetUtcGuess), timezone);
    const adjusted1 = targetUtcGuess - offset1;
    const offset2 = getOffsetMs(new Date(adjusted1), timezone);
    if (offset2 === offset1) {
      return new Date(adjusted1).toISOString();
    }
    const adjusted2 = targetUtcGuess - offset2;
    return new Date(adjusted2).toISOString();
  } catch {
    return null;
  }
}

/**
 * Formats a UTC ISO timestamp as wall-clock `YYYY-MM-DD HH:mm:ss` in an explicit IANA timezone.
 */
export function utcIsoToZonedWallTime(utcIso: string | null | undefined, timezone: string): string | null {
  if (!utcIso || utcIso.startsWith('0001-01-01')) return null;
  const date = new Date(utcIso);
  if (Number.isNaN(date.getTime())) return null;
  try {
    const p = getZonedParts(date, timezone);
    const pad = (n: number) => String(n).padStart(2, '0');
    return `${p.year}-${pad(p.month)}-${pad(p.day)} ${pad(p.hour)}:${pad(p.minute)}:${pad(p.second)}`;
  } catch {
    return null;
  }
}
