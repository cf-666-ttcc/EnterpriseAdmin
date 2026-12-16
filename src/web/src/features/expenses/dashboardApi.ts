import { apiRequest } from '@/api/client';

export interface DashboardSummary {
  pendingApprovalCount: number;
  myDraftCount: number;
  myPendingCount: number;
  myApprovedCount: number;
  visibleTotalCount: number;
  visibleTotalAmountCny: string;
}

export const dashboardKeys = {
  all: ['dashboard'] as const,
  summary: ['dashboard', 'summary'] as const,
};

export const expenseDashboardApi = {
  getSummary: (signal?: AbortSignal) =>
    apiRequest<DashboardSummary>('/api/v1/dashboard/summary', { signal }),
};
