import { apiRequest } from '@/api/client';
import type { BackgroundJobDto } from './types';
import type { PagedResult } from '@/api/types';

export const jobsApi = {
  list: (page = 1, pageSize = 20, signal?: AbortSignal) =>
    apiRequest<PagedResult<BackgroundJobDto>>('/api/v1/jobs', {
      query: { page, pageSize },
      signal,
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
