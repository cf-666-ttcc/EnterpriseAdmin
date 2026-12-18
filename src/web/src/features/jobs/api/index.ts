import { openapiClient, unwrapOpenApi } from '@/api/openapiClient';
import type {
  BackgroundJobDto,
  CreateRecurringTaskRequest,
  JobsListQuery,
  RecurringTaskDto,
  RecurringTasksListQuery,
  RecurringTaskTemplateDto,
  UpdateRecurringTaskRequest,
} from '../types';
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

  getResultDownloadUrl: (id: string) =>
    `/api/v1/jobs/${encodeURIComponent(id)}/result`,
};

export const recurringTasksApi = {
  listTemplates: (signal?: AbortSignal) =>
    unwrapOpenApi<RecurringTaskTemplateDto[]>(
      openapiClient.GET('/api/v1/recurring-tasks/templates', { signal }),
      'GET',
    ),

  list: (
    page = 1,
    pageSize = 20,
    signal?: AbortSignal,
    filters?: Omit<RecurringTasksListQuery, 'page' | 'pageSize'>,
  ) =>
    unwrapOpenApi<PagedResult<RecurringTaskDto>>(
      openapiClient.GET('/api/v1/recurring-tasks', {
        params: {
          query: {
            page,
            pageSize,
            keyword: filters?.keyword || undefined,
            templateKey: filters?.templateKey || undefined,
            isEnabled: filters?.isEnabled,
          },
        },
        signal,
      }),
      'GET',
    ),

  create: (body: CreateRecurringTaskRequest) =>
    unwrapOpenApi<RecurringTaskDto>(
      openapiClient.POST('/api/v1/recurring-tasks', { body }),
      'POST',
      { suppressGlobalError: true },
    ),

  update: (id: string, body: UpdateRecurringTaskRequest) =>
    unwrapOpenApi<RecurringTaskDto>(
      openapiClient.PUT('/api/v1/recurring-tasks/{id}', {
        params: { path: { id } },
        body,
      }),
      'PUT',
      { suppressGlobalError: true },
    ),

  toggle: (id: string, isEnabled: boolean) =>
    unwrapOpenApi<RecurringTaskDto>(
      openapiClient.POST('/api/v1/recurring-tasks/{id}/toggle', {
        params: { path: { id } },
        body: { isEnabled },
      }),
      'POST',
    ),

  trigger: (id: string) =>
    unwrapOpenApi<void>(
      openapiClient.POST('/api/v1/recurring-tasks/{id}/trigger', {
        params: { path: { id } },
      }),
      'POST',
    ),

  remove: (id: string) =>
    unwrapOpenApi<void>(
      openapiClient.DELETE('/api/v1/recurring-tasks/{id}', {
        params: { path: { id } },
      }),
      'DELETE',
    ),
};
