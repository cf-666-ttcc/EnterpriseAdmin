import type { ScheduleListQuery } from '../types';

export const schedulesKeys = {
  all: ['schedules'] as const,
  catalog: ['schedules', 'catalog'] as const,
  list: (query: ScheduleListQuery) => ['schedules', 'list', query] as const,
  detail: (id: string | null) => ['schedules', 'detail', id] as const,
  runs: (id: string | null, page: number, pageSize: number) =>
    ['schedules', 'runs', id, { page, pageSize }] as const,
};
