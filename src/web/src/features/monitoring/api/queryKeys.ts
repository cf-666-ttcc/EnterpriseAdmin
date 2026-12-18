import type { AlertsListQuery } from '../types';

export const monitoringKeys = {
  all: ['monitoring'] as const,
  overview: ['monitoring', 'overview'] as const,
  alertsAll: ['monitoring', 'alerts'] as const,
  alertsList: (params: AlertsListQuery) => ['monitoring', 'alerts', 'list', params] as const,
  alertDetail: (id: string) => ['monitoring', 'alerts', 'detail', id] as const,
  rules: ['monitoring', 'rules'] as const,
};
