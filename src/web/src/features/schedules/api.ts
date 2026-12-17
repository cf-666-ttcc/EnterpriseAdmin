import { apiRequest } from '@/api/client';
import type { PagedResult } from '@/api/types';
import type {
  CreateScheduleInput,
  HandoverScheduleInput,
  JobScheduleDto,
  ManualRunScheduleInput,
  PauseScheduleInput,
  ResumeScheduleInput,
  SchedulableJobCatalogItem,
  ScheduleListQuery,
  SchedulePreviewDto,
  SchedulePreviewInput,
  ScheduleRunDto,
  UpdateScheduleInput,
} from './types';

const scheduleUrl = (id: string) => `/api/v1/schedules/${encodeURIComponent(id)}`;

export const schedulesApi = {
  catalog: (signal?: AbortSignal) =>
    apiRequest<SchedulableJobCatalogItem[]>('/api/v1/schedules/catalog', { signal }),

  list: (query: ScheduleListQuery, signal?: AbortSignal) =>
    apiRequest<PagedResult<JobScheduleDto>>('/api/v1/schedules', {
      query: {
        page: query.page ?? 1,
        pageSize: query.pageSize ?? 20,
        status: query.status || undefined,
        jobType: query.jobType || undefined,
        needsHandover: query.needsHandover,
        keyword: query.keyword?.trim() || undefined,
      },
      signal,
    }),

  get: (id: string, signal?: AbortSignal) =>
    apiRequest<JobScheduleDto>(scheduleUrl(id), { signal }),

  preview: (input: SchedulePreviewInput) =>
    apiRequest<SchedulePreviewDto>('/api/v1/schedules/preview', {
      method: 'POST',
      body: input,
      suppressValidationError: true,
    }),

  create: (input: CreateScheduleInput) =>
    apiRequest<JobScheduleDto>('/api/v1/schedules', {
      method: 'POST',
      body: input,
      suppressValidationError: true,
    }),

  update: (id: string, input: UpdateScheduleInput) =>
    apiRequest<JobScheduleDto>(scheduleUrl(id), {
      method: 'PATCH',
      body: input,
      suppressValidationError: true,
    }),

  pause: (id: string, input: PauseScheduleInput) =>
    apiRequest<JobScheduleDto>(`${scheduleUrl(id)}/pause`, {
      method: 'POST',
      body: input,
    }),

  resume: (id: string, input: ResumeScheduleInput) =>
    apiRequest<JobScheduleDto>(`${scheduleUrl(id)}/resume`, {
      method: 'POST',
      body: input,
    }),

  handover: (id: string, input: HandoverScheduleInput) =>
    apiRequest<JobScheduleDto>(`${scheduleUrl(id)}/handover`, {
      method: 'POST',
      body: input,
      suppressValidationError: true,
    }),

  runNow: (id: string, input: ManualRunScheduleInput = {}) =>
    apiRequest<ScheduleRunDto>(`${scheduleUrl(id)}/run`, {
      method: 'POST',
      body: input,
    }),

  listRuns: (id: string, page = 1, pageSize = 20, signal?: AbortSignal) =>
    apiRequest<PagedResult<ScheduleRunDto>>(`${scheduleUrl(id)}/runs`, {
      query: { page, pageSize },
      signal,
    }),

  retryRun: (id: string, runId: string) =>
    apiRequest<ScheduleRunDto>(`${scheduleUrl(id)}/runs/${encodeURIComponent(runId)}/retry`, {
      method: 'POST',
    }),

  getJobResultDownloadUrl: (jobId: string) =>
    `/api/v1/jobs/${encodeURIComponent(jobId)}/result`,
};
