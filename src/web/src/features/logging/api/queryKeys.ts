import type {
  AccessLogListParams,
  AuthLogListParams,
  DataChangeLogListParams,
  ExceptionLogListParams,
  FieldChangeLogListParams,
  LogCorrelationParams,
  OperationLogListParams,
  OutboundHttpLogListParams,
  PermissionChangeLogListParams,
  PolicyHitLogListParams,
  SystemEventLogListParams,
} from '../types';

export const loggingKeys = {
  all: ['logging'] as const,
  access: (params: AccessLogListParams) => ['logging', 'access', params] as const,
  operations: (params: OperationLogListParams) => ['logging', 'operations', params] as const,
  auth: (params: AuthLogListParams) => ['logging', 'auth', params] as const,
  exceptions: (params: ExceptionLogListParams) => ['logging', 'exceptions', params] as const,
  dataChanges: (params: DataChangeLogListParams) => ['logging', 'data-changes', params] as const,
  fieldChanges: (params: FieldChangeLogListParams) => ['logging', 'field-changes', params] as const,
  permissionChanges: (params: PermissionChangeLogListParams) =>
    ['logging', 'permission-changes', params] as const,
  policyHits: (params: PolicyHitLogListParams) => ['logging', 'policy-hits', params] as const,
  outboundHttp: (params: OutboundHttpLogListParams) =>
    ['logging', 'outbound-http', params] as const,
  systemEvents: (params: SystemEventLogListParams) =>
    ['logging', 'system-events', params] as const,
  correlate: (params: LogCorrelationParams) => ['logging', 'correlate', params] as const,
};
