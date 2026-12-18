import { openapiClient, unwrapOpenApi } from '@/api/openapiClient';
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
} from '../types';

export const schedulesApi = {
  catalog: (signal?: AbortSignal) =>
    unwrapOpenApi<SchedulableJobCatalogItem[]>(
      openapiClient.GET('/api/v1/schedules/catalog', { signal }),
      'GET',
    ),

  list: (query: ScheduleListQuery, signal?: AbortSignal) =>
    unwrapOpenApi<PagedResult<JobScheduleDto>>(
      openapiClient.GET('/api/v1/schedules', {
        params: {
          query: {
            page: query.page ?? 1,
            pageSize: query.pageSize ?? 20,
            status: query.status || undefined,
            jobType: query.jobType || undefined,
            needsHandover: query.needsHandover,
            keyword: query.keyword?.trim() || undefined,
          },
        },
        signal,
      }),
      'GET',
    ),

  get: (id: string, signal?: AbortSignal) =>
    unwrapOpenApi<JobScheduleDto>(
      openapiClient.GET('/api/v1/schedules/{id}', {
        params: { path: { id } },
        signal,
      }),
      'GET',
    ),

  preview: (input: SchedulePreviewInput) =>
    unwrapOpenApi<SchedulePreviewDto>(
      openapiClient.POST('/api/v1/schedules/preview', {
        body: {
          scheduleKind: input.scheduleKind,
          cronExpression: input.cronExpression ?? null,
          oneShotAtUtc: input.oneShotAtUtc ?? null,
          timezone: input.timezone,
          count: input.count ?? null,
        },
      }),
      'POST',
    ),

  create: (input: CreateScheduleInput) =>
    unwrapOpenApi<JobScheduleDto>(
      openapiClient.POST('/api/v1/schedules', {
        body: {
          name: input.name,
          jobType: input.jobType,
          payloadVersion: input.payloadVersion ?? null,
          payloadJson: input.payloadJson ?? null,
          scheduleKind: input.scheduleKind,
          cronExpression: input.cronExpression ?? null,
          oneShotAtUtc: input.oneShotAtUtc ?? null,
          timezone: input.timezone,
          ownerId: input.ownerId ?? null,
          overlapPolicy: input.overlapPolicy ?? null,
          misfirePolicy: input.misfirePolicy ?? null,
          expiresAtUtc: input.expiresAtUtc ?? null,
        },
      }),
      'POST',
    ),

  update: (id: string, input: UpdateScheduleInput) =>
    unwrapOpenApi<JobScheduleDto>(
      openapiClient.PATCH('/api/v1/schedules/{id}', {
        params: { path: { id } },
        body: input,
      }),
      'PATCH',
    ),

  pause: (id: string, input: PauseScheduleInput) =>
    unwrapOpenApi<JobScheduleDto>(
      openapiClient.POST('/api/v1/schedules/{id}/pause', {
        params: { path: { id } },
        body: input,
      }),
      'POST',
    ),

  resume: (id: string, input: ResumeScheduleInput) =>
    unwrapOpenApi<JobScheduleDto>(
      openapiClient.POST('/api/v1/schedules/{id}/resume', {
        params: { path: { id } },
        body: input,
      }),
      'POST',
    ),

  handover: (id: string, input: HandoverScheduleInput) =>
    unwrapOpenApi<JobScheduleDto>(
      openapiClient.POST('/api/v1/schedules/{id}/handover', {
        params: { path: { id } },
        body: input,
      }),
      'POST',
    ),

  runNow: (id: string, input: ManualRunScheduleInput = {}) =>
    unwrapOpenApi<ScheduleRunDto>(
      openapiClient.POST('/api/v1/schedules/{id}/run', {
        params: { path: { id } },
        body: input,
      }),
      'POST',
    ),

  listRuns: (id: string, page = 1, pageSize = 20, signal?: AbortSignal) =>
    unwrapOpenApi<PagedResult<ScheduleRunDto>>(
      openapiClient.GET('/api/v1/schedules/{id}/runs', {
        params: {
          path: { id },
          query: { page, pageSize },
        },
        signal,
      }),
      'GET',
    ),

  retryRun: (id: string, runId: string) =>
    unwrapOpenApi<ScheduleRunDto>(
      openapiClient.POST('/api/v1/schedules/{id}/runs/{runId}/retry', {
        params: { path: { id, runId } },
      }),
      'POST',
    ),

  getJobResultDownloadUrl: (jobId: string) =>
    `/api/v1/jobs/${encodeURIComponent(jobId)}/result`,
};
