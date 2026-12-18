import type { AuditEventListParams, AuditReferenceType, LoginLogListParams } from '../types';

export const auditKeys = {
  all: ['audit-events'] as const,
  list: (params: AuditEventListParams) => ['audit-events', params] as const,
  detail: (id: string | null | undefined) => ['audit-events', 'detail', id] as const,
  lookup: (refType: AuditReferenceType | null | undefined, refId: string | null | undefined) =>
    ['audit-events', 'lookup', refType, refId] as const,
};

export const loginLogsKeys = {
  all: ['login-logs'] as const,
  list: (params: LoginLogListParams) => ['login-logs', 'list', params] as const,
  summary: ['login-logs', 'summary'] as const,
  mine: (page: number, pageSize: number) => ['login-logs', 'mine', { page, pageSize }] as const,
};
