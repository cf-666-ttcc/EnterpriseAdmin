import { openapiClient, unwrapOpenApi } from '@/api/openapiClient';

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
    unwrapOpenApi<DashboardSummary>(
      openapiClient.GET('/api/v1/dashboard/summary', { signal }),
      'GET',
    ),
};
