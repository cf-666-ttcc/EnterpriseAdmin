import { handleApiErrorResponse, handleApiNetworkError } from '@/api/client';
import { openapiClient, unwrapOpenApi } from '@/api/openapiClient';
import type { EnqueuedJobResponse } from '@/features/jobs/types';
import type {
  AuditEventDetailDto,
  AuditEventDto,
  AuditEventListParams,
  AuditReferenceType,
  DataDiffLogDto,
  DiffLogListParams,
  EventLogDto,
  EventLogListParams,
  EventLogSummaryDto,
  ExceptionLogDto,
  ExceptionLogListParams,
  ExceptionLogSummaryDto,
  ExportAuditEventsInput,
  FileLogDto,
  FileLogListParams,
  FileLogSummaryDto,
  LoginLogDto,
  LoginLogListParams,
  LoginLogSummaryDto,
  MessageLogDto,
  MessageLogListParams,
  MessageLogSummaryDto,
  RequestLogDto,
  RequestLogListParams,
  RequestLogSummaryDto,
  TraceTimelineDto,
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

  listExceptionLogs: (params: ExceptionLogListParams, signal?: AbortSignal) =>
    unwrapOpenApi<PagedResult<ExceptionLogDto>>(
      openapiClient.GET('/api/v1/logs/exceptions', {
        params: {
          query: {
            page: params.page ?? 1,
            pageSize: params.pageSize ?? 20,
            source: params.source,
            severity: params.severity,
            exceptionType: params.exceptionType,
            requestPath: params.requestPath,
            statusCode: params.statusCode,
            traceId: params.traceId,
            fromUtc: params.fromUtc,
            toUtc: params.toUtc,
          },
        },
        signal,
      }),
      'GET',
    ),

  getExceptionLogSummary: (signal?: AbortSignal) =>
    unwrapOpenApi<ExceptionLogSummaryDto>(
      openapiClient.GET('/api/v1/logs/exceptions/summary', { signal }),
      'GET',
    ),

  getExceptionLogDetail: (id: string, signal?: AbortSignal) =>
    unwrapOpenApi<ExceptionLogDto>(
      openapiClient.GET('/api/v1/logs/exceptions/{id}', {
        params: { path: { id } },
        signal,
      }),
      'GET',
    ),

  listDiffLogs: (params: DiffLogListParams, signal?: AbortSignal) =>
    unwrapOpenApi<PagedResult<DataDiffLogDto>>(
      openapiClient.GET('/api/v1/logs/diffs', {
        params: {
          query: {
            page: params.page ?? 1,
            pageSize: params.pageSize ?? 20,
            entityType: params.entityType,
            tableName: params.tableName,
            entityId: params.entityId,
            operation: params.operation,
            actorName: params.actorName,
            traceId: params.traceId,
            fromUtc: params.fromUtc,
            toUtc: params.toUtc,
          },
        },
        signal,
      }),
      'GET',
    ),

  getDiffLogDetail: (id: string, signal?: AbortSignal) =>
    unwrapOpenApi<DataDiffLogDto>(
      openapiClient.GET('/api/v1/logs/diffs/{id}', {
        params: { path: { id } },
        signal,
      }),
      'GET',
    ),

  listRequestLogs: (params: RequestLogListParams, signal?: AbortSignal) =>
    unwrapOpenApi<PagedResult<RequestLogDto>>(
      openapiClient.GET('/api/v1/logs/requests', {
        params: {
          query: {
            page: params.page ?? 1,
            pageSize: params.pageSize ?? 20,
            httpMethod: params.httpMethod,
            requestPath: params.requestPath,
            statusCode: params.statusCode,
            statusClass: params.statusClass,
            isSlow: params.isSlow,
            actorName: params.actorName,
            clientIp: params.clientIp,
            traceId: params.traceId,
            fromUtc: params.fromUtc,
            toUtc: params.toUtc,
          },
        },
        signal,
      }),
      'GET',
    ),

  getRequestLogSummary: (signal?: AbortSignal) =>
    unwrapOpenApi<RequestLogSummaryDto>(
      openapiClient.GET('/api/v1/logs/requests/summary', { signal }),
      'GET',
    ),

  listMessageLogs: (params: MessageLogListParams, signal?: AbortSignal) =>
    unwrapOpenApi<PagedResult<MessageLogDto>>(
      openapiClient.GET('/api/v1/logs/messages', {
        params: {
          query: {
            page: params.page ?? 1,
            pageSize: params.pageSize ?? 20,
            channel: params.channel,
            category: params.category,
            status: params.status,
            recipientName: params.recipientName,
            traceId: params.traceId,
            fromUtc: params.fromUtc,
            toUtc: params.toUtc,
          },
        },
        signal,
      }),
      'GET',
    ),

  getMessageLogSummary: (signal?: AbortSignal) =>
    unwrapOpenApi<MessageLogSummaryDto>(
      openapiClient.GET('/api/v1/logs/messages/summary', { signal }),
      'GET',
    ),

  listEventLogs: (params: EventLogListParams, signal?: AbortSignal) =>
    unwrapOpenApi<PagedResult<EventLogDto>>(
      openapiClient.GET('/api/v1/logs/events', {
        params: {
          query: {
            page: params.page ?? 1,
            pageSize: params.pageSize ?? 20,
            eventType: params.eventType,
            eventName: params.eventName,
            direction: params.direction,
            status: params.status,
            sourceModule: params.sourceModule,
            traceId: params.traceId,
            fromUtc: params.fromUtc,
            toUtc: params.toUtc,
          },
        },
        signal,
      }),
      'GET',
    ),

  getEventLogSummary: (signal?: AbortSignal) =>
    unwrapOpenApi<EventLogSummaryDto>(
      openapiClient.GET('/api/v1/logs/events/summary', { signal }),
      'GET',
    ),

  listFileLogs: (params: FileLogListParams, signal?: AbortSignal) =>
    unwrapOpenApi<PagedResult<FileLogDto>>(
      openapiClient.GET('/api/v1/logs/files', {
        params: {
          query: {
            page: params.page ?? 1,
            pageSize: params.pageSize ?? 20,
            action: params.action,
            outcome: params.outcome,
            fileName: params.fileName,
            purpose: params.purpose,
            actorName: params.actorName,
            traceId: params.traceId,
            fromUtc: params.fromUtc,
            toUtc: params.toUtc,
          },
        },
        signal,
      }),
      'GET',
    ),

  getFileLogSummary: (signal?: AbortSignal) =>
    unwrapOpenApi<FileLogSummaryDto>(
      openapiClient.GET('/api/v1/logs/files/summary', { signal }),
      'GET',
    ),

  getTraceTimeline: (traceId: string, signal?: AbortSignal) =>
    unwrapOpenApi<TraceTimelineDto>(
      openapiClient.GET('/api/v1/logs/trace/{traceId}', {
        params: { path: { traceId } },
        signal,
      }),
      'GET',
    ),
};
