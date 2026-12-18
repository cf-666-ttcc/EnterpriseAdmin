import type { AuditEventListParams, AuditReferenceType } from '../types';

export const auditKeys = {
  all: ['audit-events'] as const,
  list: (params: AuditEventListParams) => ['audit-events', params] as const,
  detail: (id: string | null | undefined) => ['audit-events', 'detail', id] as const,
  lookup: (refType: AuditReferenceType | null | undefined, refId: string | null | undefined) =>
    ['audit-events', 'lookup', refType, refId] as const,
};
