import { handleApiErrorResponse, handleApiNetworkError } from '@/api/client';
import { openapiClient, unwrapOpenApi } from '@/api/openapiClient';
import type { EnqueuedJobResponse } from '@/features/jobs/types';
import type {
  AuditEventDetailDto,
  AuditEventDto,
  AuditEventListParams,
  AuditReferenceType,
  ExportAuditEventsInput,
  LoginLogDto,
  LoginLogListParams,
  LoginLogSummaryDto,
} from '../types';
import type { PagedResult } from '@/api/types';

async function fetchAuditDetailJson(url: string, signal?: AbortSignal): Promise<AuditEventDetailDto> {
  let response: Response;
  try {
    response = await fetch(url, {
      method: 'GET',
      credentials: 'include',
      headers: { Accept: 'application/json' },
      signal,
    });
  } catch (err) {
    handleApiNetworkError(err, { suppressGlobalError: true });
  }

  if (!response.ok) {
    await handleApiErrorResponse(response, 'GET', { suppressGlobalError: true });
  }

  return (await response.json()) as AuditEventDetailDto;
}

export const auditApi = {
  list: (params: AuditEventListParams, signal?: AbortSignal) =>
    unwrapOpenApi<PagedResult<AuditEventDto>>(
      openapiClient.GET('/api/v1/audit-events', {
        params: {
          query: {
            page: params.page ?? 1,
            pageSize: params.pageSize ?? 20,
            action: params.action,
            traceId: params.traceId,
            actorId: params.actorId,
            actorName: params.actorName,
            resourceType: params.resourceType,
            resourceId: params.resourceId,
            outcome: params.outcome,
            clientIp: params.clientIp,
            fromUtc: params.fromUtc,
            toUtc: params.toUtc,
          },
        },
        signal,
      }),
      'GET',
    ),

  exportEvents: (input: ExportAuditEventsInput) =>
    unwrapOpenApi<EnqueuedJobResponse>(
      openapiClient.POST('/api/v1/audit-events/exports', {
        body: {
          action: input.action ?? null,
          traceId: input.traceId ?? null,
          actorId: input.actorId ?? null,
          actorName: input.actorName ?? null,
          resourceType: input.resourceType ?? null,
          resourceId: input.resourceId ?? null,
          outcome: input.outcome ?? null,
          clientIp: input.clientIp ?? null,
          fromUtc: input.fromUtc ?? null,
          toUtc: input.toUtc ?? null,
        },
      }),
      'POST',
    ),

  getDetail: (id: string, signal?: AbortSignal) =>
    fetchAuditDetailJson(`/api/v1/audit-events/${encodeURIComponent(id)}/detail`, signal),

  lookup: (refType: AuditReferenceType, refId: string, signal?: AbortSignal) => {
    const query = new URLSearchParams({ refType, refId });
    return fetchAuditDetailJson(`/api/v1/audit-events/lookup?${query.toString()}`, signal);
  },

  listLoginLogs: (params: LoginLogListParams, signal?: AbortSignal) =>
    unwrapOpenApi<PagedResult<LoginLogDto>>(
      openapiClient.GET('/api/v1/login-logs', {
        params: {
          query: {
            page: params.page ?? 1,
            pageSize: params.pageSize ?? 20,
            userName: params.userName,
            userId: params.userId,
            eventType: params.eventType,
            clientIp: params.clientIp,
            fromUtc: params.fromUtc,
            toUtc: params.toUtc,
          },
        },
        signal,
      }),
      'GET',
    ),

  getLoginLogSummary: (signal?: AbortSignal) =>
    unwrapOpenApi<LoginLogSummaryDto>(
      openapiClient.GET('/api/v1/login-logs/summary', { signal }),
      'GET',
    ),

  listMyLoginLogs: (params: { page?: number; pageSize?: number } = {}, signal?: AbortSignal) =>
    unwrapOpenApi<PagedResult<LoginLogDto>>(
      openapiClient.GET('/api/v1/me/login-logs', {
        params: {
          query: {
            page: params.page ?? 1,
            pageSize: params.pageSize ?? 20,
          },
        },
        signal,
      }),
      'GET',
    ),
};
