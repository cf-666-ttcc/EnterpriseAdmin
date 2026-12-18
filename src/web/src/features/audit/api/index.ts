import { openapiClient, unwrapOpenApi } from '@/api/openapiClient';
import type { AuditEventDto, AuditEventListParams } from '../types';
import type { PagedResult } from '@/api/types';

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
};
