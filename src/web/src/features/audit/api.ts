import { apiRequest } from '@/api/client';
import type { AuditEventDto, AuditEventListParams } from './types';
import type { PagedResult } from '@/api/types';

export const auditApi = {
  list: (params: AuditEventListParams, signal?: AbortSignal) =>
    apiRequest<PagedResult<AuditEventDto>>('/api/v1/audit-events', {
      query: {
        page: params.page ?? 1,
        pageSize: params.pageSize ?? 20,
        action: params.action,
        traceId: params.traceId,
        fromUtc: params.fromUtc,
        toUtc: params.toUtc,
      },
      signal,
      suppressValidationError: true,
    }),
};
