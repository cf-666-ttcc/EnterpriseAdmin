import { openapiClient, unwrapOpenApi } from '@/api/openapiClient';
import type { BackgroundJobDto, JobsListQuery } from '../types';
import type { PagedResult } from '@/api/types';

export const jobsApi = {
  list: (page = 1, pageSize = 20, signal?: AbortSignal, filters?: Omit<JobsListQuery, 'page' | 'pageSize'>) =>
    unwrapOpenApi<PagedResult<BackgroundJobDto>>(
      openapiClient.GET('/api/v1/jobs', {
        params: {
          query: {
            page,
            pageSize,
            jobType: filters?.jobType || undefined,
            status: filters?.status || undefined,
            fromUtc: filters?.fromUtc || undefined,
            toUtc: filters?.toUtc || undefined,
          },
        },
        signal,
      }),
      'GET',
    ),

  listRecent: (limit = 5, signal?: AbortSignal) =>
    unwrapOpenApi<PagedResult<BackgroundJobDto>>(
      openapiClient.GET('/api/v1/jobs', {
        params: {
          query: { page: 1, pageSize: limit },
        },
        signal,
      }),
      'GET',
      { suppressGlobalError: true },
    ),

  get: (id: string, signal?: AbortSignal) =>
    unwrapOpenApi<BackgroundJobDto>(
      openapiClient.GET('/api/v1/jobs/{id}', {
        params: { path: { id } },
        signal,
      }),
      'GET',
    ),

  retry: (id: string) =>
    unwrapOpenApi<BackgroundJobDto>(
      openapiClient.POST('/api/v1/jobs/{id}/retry', {
        params: { path: { id } },
      }),
      'POST',
    ),

  getResultDownloadUrl: (id: string) =>
    `/api/v1/jobs/${encodeURIComponent(id)}/result`,
};
