import { apiRequest } from '@/api/client';
import type { DashboardSummary } from './types';

export const dashboardApi = {
  getSummary: (signal?: AbortSignal) =>
    apiRequest<DashboardSummary>('/api/v1/dashboard/summary', { signal }),
};
