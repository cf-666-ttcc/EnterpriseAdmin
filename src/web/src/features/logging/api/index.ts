import { openapiClient, unwrapOpenApi } from '@/api/openapiClient';
import type { PagedResult } from '@/api/types';
import type {
  AccessLogDto,
  AccessLogListParams,
  AuthLogDto,
  AuthLogListParams,
  DataChangeLogDto,
  DataChangeLogListParams,
  ExceptionLogDto,
  ExceptionLogListParams,
  FieldChangeLogDto,
  FieldChangeLogListParams,
  LogCorrelationParams,
  LogCorrelationResultDto,
  LogExportJobAcceptedDto,
  OperationLogDto,
  OperationLogExportInput,
  OperationLogListParams,
  OutboundHttpLogDto,
  OutboundHttpLogListParams,
  PermissionChangeLogDto,
  PermissionChangeLogListParams,
  PolicyHitLogDto,
  PolicyHitLogListParams,
  SystemEventLogDto,
  SystemEventLogListParams,
} from '../types';

export const loggingApi = {
  listAccess: (params: AccessLogListParams, signal?: AbortSignal) =>
    unwrapOpenApi<PagedResult<AccessLogDto>>(
      openapiClient.GET('/api/v1/logging/access', {
        params: { query: params },
        signal,
      }),
      'GET',
    ),

  listOperations: (params: OperationLogListParams, signal?: AbortSignal) =>
    unwrapOpenApi<PagedResult<OperationLogDto>>(
      openapiClient.GET('/api/v1/logging/operations', {
        params: { query: params },
        signal,
      }),
      'GET',
    ),

  exportOperations: (input: OperationLogExportInput) =>
    unwrapOpenApi<LogExportJobAcceptedDto>(
      openapiClient.POST('/api/v1/logging/operations/export', {
        body: input,
      }),
      'POST',
    ),

  listAuth: (params: AuthLogListParams, signal?: AbortSignal) =>
    unwrapOpenApi<PagedResult<AuthLogDto>>(
      openapiClient.GET('/api/v1/logging/auth', {
        params: { query: params },
        signal,
      }),
      'GET',
    ),

  listExceptions: (params: ExceptionLogListParams, signal?: AbortSignal) =>
    unwrapOpenApi<PagedResult<ExceptionLogDto>>(
      openapiClient.GET('/api/v1/logging/exceptions', {
        params: { query: params },
        signal,
      }),
      'GET',
    ),

  listDataChanges: (params: DataChangeLogListParams, signal?: AbortSignal) =>
    unwrapOpenApi<PagedResult<DataChangeLogDto>>(
      openapiClient.GET('/api/v1/logging/data-changes', {
        params: { query: params },
        signal,
      }),
      'GET',
    ),

  listFieldChanges: (params: FieldChangeLogListParams, signal?: AbortSignal) =>
    unwrapOpenApi<PagedResult<FieldChangeLogDto>>(
      openapiClient.GET('/api/v1/logging/field-changes', {
        params: { query: params },
        signal,
      }),
      'GET',
    ),

  listPermissionChanges: (params: PermissionChangeLogListParams, signal?: AbortSignal) =>
    unwrapOpenApi<PagedResult<PermissionChangeLogDto>>(
      openapiClient.GET('/api/v1/logging/permission-changes', {
        params: { query: params },
        signal,
      }),
      'GET',
    ),

  listPolicyHits: (params: PolicyHitLogListParams, signal?: AbortSignal) =>
    unwrapOpenApi<PagedResult<PolicyHitLogDto>>(
      openapiClient.GET('/api/v1/logging/policy-hits', {
        params: { query: params },
        signal,
      }),
      'GET',
    ),

  listOutboundHttp: (params: OutboundHttpLogListParams, signal?: AbortSignal) =>
    unwrapOpenApi<PagedResult<OutboundHttpLogDto>>(
      openapiClient.GET('/api/v1/logging/outbound-http', {
        params: { query: params },
        signal,
      }),
      'GET',
    ),

  listSystemEvents: (params: SystemEventLogListParams, signal?: AbortSignal) =>
    unwrapOpenApi<PagedResult<SystemEventLogDto>>(
      openapiClient.GET('/api/v1/logging/system-events', {
        params: { query: params },
        signal,
      }),
      'GET',
    ),

  correlate: (params: LogCorrelationParams, signal?: AbortSignal) =>
    unwrapOpenApi<LogCorrelationResultDto>(
      openapiClient.GET('/api/v1/logging/correlate', {
        params: { query: params },
        signal,
      }),
      'GET',
    ),
};
