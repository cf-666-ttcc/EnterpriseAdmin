import type { JobsListQuery } from '../types';

export const jobsKeys = {
  all: ['jobs'] as const,
  recentCard: ['jobs', 'recent-card'] as const,
  detail: (id?: string) => ['jobs', 'detail', id] as const,
  list: (query: JobsListQuery) => ['jobs', 'list', query] as const,
};
