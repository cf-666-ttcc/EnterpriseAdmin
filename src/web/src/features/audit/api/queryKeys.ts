import type { AuditEventListParams } from '../types';

export const auditKeys = {
  all: ['audit-events'] as const,
  list: (params: AuditEventListParams) => ['audit-events', params] as const,
};
