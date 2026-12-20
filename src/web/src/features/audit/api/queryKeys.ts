import type {
  AuditEventListParams,
  AuditReferenceType,
  DiffLogListParams,
  EventLogListParams,
  ExceptionLogListParams,
  FileLogListParams,
  LoginLogListParams,
  MessageLogListParams,
  RequestLogListParams,
} from '../types';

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

export const structuredLogsKeys = {
  exceptionsList: (params: ExceptionLogListParams) => ['logs', 'exceptions', 'list', params] as const,
  exceptionsSummary: ['logs', 'exceptions', 'summary'] as const,
  exceptionDetail: (id: string | null | undefined) => ['logs', 'exceptions', 'detail', id] as const,

  diffsList: (params: DiffLogListParams) => ['logs', 'diffs', 'list', params] as const,
  diffDetail: (id: string | null | undefined) => ['logs', 'diffs', 'detail', id] as const,

  requestsList: (params: RequestLogListParams) => ['logs', 'requests', 'list', params] as const,
  requestsSummary: ['logs', 'requests', 'summary'] as const,

  messagesList: (params: MessageLogListParams) => ['logs', 'messages', 'list', params] as const,
  messagesSummary: ['logs', 'messages', 'summary'] as const,

  eventsList: (params: EventLogListParams) => ['logs', 'events', 'list', params] as const,
  eventsSummary: ['logs', 'events', 'summary'] as const,

  filesList: (params: FileLogListParams) => ['logs', 'files', 'list', params] as const,
  filesSummary: ['logs', 'files', 'summary'] as const,

  traceTimeline: (traceId: string | null | undefined) => ['logs', 'trace', traceId] as const,
};
