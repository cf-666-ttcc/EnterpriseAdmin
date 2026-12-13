import type { AuditEventListParams, ExpenseListParams, UserListParams } from '@/api/types';

/**
 * Centralized React Query key factory preventing cross-page cache key drift and missed invalidations.
 */
export const queryKeys = {
  dashboard: ['dashboard'] as const,
  expenses: {
    all: ['expenses'] as const,
    list: (params: ExpenseListParams) => ['expenses', 'list', params] as const,
    pending: (params: ExpenseListParams) => ['expenses', 'pending', params] as const,
    detail: (id: string) => ['expenses', 'detail', id] as const,
    timeline: (id: string) => ['expenses', 'detail', id, 'timeline'] as const,
  },
  departments: {
    all: ['departments'] as const,
    tree: ['departments', 'tree'] as const,
  },
  users: {
    all: ['users'] as const,
    list: (params: UserListParams) => ['users', 'list', params] as const,
  },
  roles: {
    all: ['roles'] as const,
    catalog: ['permissions', 'catalog'] as const,
  },
  menus: {
    all: ['menus'] as const,
    tree: ['menus', 'tree'] as const,
  },
  audit: {
    all: ['audit-events'] as const,
    list: (params: AuditEventListParams) => ['audit-events', params] as const,
  },
  jobs: {
    all: ['jobs'] as const,
    list: (page: number, pageSize: number) => ['jobs', { page, pageSize }] as const,
  },
  dictionaries: {
    all: ['dictionaries'] as const,
  },
  settings: {
    all: ['system-settings'] as const,
  },
  notifications: {
    all: ['notifications'] as const,
    unreadCount: ['notifications', 'unread-count'] as const,
    popover: ['notifications', 'popover'] as const,
    list: (page: number, pageSize: number) => ['notifications', 'list', { page, pageSize }] as const,
  },
};
