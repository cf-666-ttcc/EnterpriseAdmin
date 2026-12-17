import { apiRequest } from '@/api/client';
import type { BackgroundJobDto, JobsListQuery } from './types';
import type { PagedResult } from '@/api/types';

export const jobsApi = {
  list: (page = 1, pageSize = 20, signal?: AbortSignal, filters?: Omit<JobsListQuery, 'page' | 'pageSize'>) =>
    apiRequest<PagedResult<BackgroundJobDto>>('/api/v1/jobs', {
      query: {
        page,
        pageSize,
        jobType: filters?.jobType || undefined,
        status: filters?.status || undefined,
        fromUtc: filters?.fromUtc || undefined,
        toUtc: filters?.toUtc || undefined,
      },
      signal,
    }),

  listRecent: (limit = 5, signal?: AbortSignal) =>
    apiRequest<PagedResult<BackgroundJobDto>>('/api/v1/jobs', {
      query: { page: 1, pageSize: limit },
      signal,
      suppressGlobalError: true,
    }),

  get: (id: string, signal?: AbortSignal) =>
    apiRequest<BackgroundJobDto>(`/api/v1/jobs/${encodeURIComponent(id)}`, { signal }),

  retry: (id: string) =>
    apiRequest<BackgroundJobDto>(`/api/v1/jobs/${encodeURIComponent(id)}/retry`, {
      method: 'POST',
    }),

  getResultDownloadUrl: (id: string) =>
    `/api/v1/jobs/${encodeURIComponent(id)}/result`,
};
