import type { JobsListQuery, RecurringTasksListQuery } from '../types';

export const jobsKeys = {
  all: ['jobs'] as const,
  recentCard: ['jobs', 'recent-card'] as const,
  detail: (id?: string) => ['jobs', 'detail', id] as const,
  list: (query: JobsListQuery) => ['jobs', 'list', query] as const,
};

export const recurringTasksKeys = {
  all: ['recurring-tasks'] as const,
  templates: ['recurring-tasks', 'templates'] as const,
  list: (query: RecurringTasksListQuery) => ['recurring-tasks', 'list', query] as const,
};
