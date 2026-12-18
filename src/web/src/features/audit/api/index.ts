import { handleApiErrorResponse, handleApiNetworkError } from '@/api/client';
import { openapiClient, unwrapOpenApi } from '@/api/openapiClient';
import type {
  AuditEventDetailDto,
  AuditEventDto,
  AuditEventListParams,
  AuditReferenceType,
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
            fromUtc: params.fromUtc,
            toUtc: params.toUtc,
          },
        },
        signal,
      }),
      'GET',
    ),

  getDetail: (id: string, signal?: AbortSignal) =>
    fetchAuditDetailJson(`/api/v1/audit-events/${encodeURIComponent(id)}/detail`, signal),

  lookup: (refType: AuditReferenceType, refId: string, signal?: AbortSignal) => {
    const query = new URLSearchParams({ refType, refId });
    return fetchAuditDetailJson(`/api/v1/audit-events/lookup?${query.toString()}`, signal);
  },
};
