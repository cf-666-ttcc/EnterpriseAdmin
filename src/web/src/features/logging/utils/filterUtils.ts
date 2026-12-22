import type { Dayjs } from 'dayjs';

export type DateRangeValue = [Dayjs | null, Dayjs | null] | null | undefined;

export function toIsoRange(range: DateRangeValue): { fromUtc?: string; toUtc?: string } {
  if (!range) return {};
  const [start, end] = range;
  return {
    fromUtc: start ? start.toDate().toISOString() : undefined,
    toUtc: end ? end.toDate().toISOString() : undefined,
  };
}

export function cleanText(value: string | null | undefined): string | undefined {
  const trimmed = value?.trim();
  return trimmed ? trimmed : undefined;
}
