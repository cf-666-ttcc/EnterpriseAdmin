import type { components } from '@openapi-schema';

export type AuditEventDto = components['schemas']['AuditEventDto'];

export interface AuditEventListParams {
  page?: number;
  pageSize?: number;
  action?: string;
  traceId?: string;
  fromUtc?: string;
  toUtc?: string;
}
