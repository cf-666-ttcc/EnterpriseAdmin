import type { components } from '@openapi-schema';

type Schemas = components['schemas'];

export type AccessLogDto = Schemas['AccessLogDto'];
export type OperationLogDto = Schemas['OperationLogDto'];
export type OperationLogExportInput = Schemas['OperationLogExportRequest'];
export type LogExportJobAcceptedDto = Schemas['LogExportJobAcceptedDto'];
export type AuthLogDto = Schemas['AuthLogDto'];
export type ExceptionLogDto = Schemas['ExceptionLogDto'];
export type DataChangeLogDto = Schemas['DataChangeLogDto'];
export type FieldChangeLogDto = Schemas['FieldChangeLogDto'];
export type PermissionChangeLogDto = Schemas['PermissionChangeLogDto'];
export type PolicyHitLogDto = Schemas['PolicyHitLogDto'];
export type OutboundHttpLogDto = Schemas['OutboundHttpLogDto'];
export type SystemEventLogDto = Schemas['SystemEventLogDto'];

export type CorrelationSummaryDto = Schemas['CorrelationSummaryDto'];
export type CorrelationTimelineItemDto = Schemas['CorrelationTimelineItemDto'];
export type CorrelationFlowNodeDto = Schemas['CorrelationFlowNodeDto'];
export type CorrelationFlowEdgeDto = Schemas['CorrelationFlowEdgeDto'];
export type CorrelationFlowGraphDto = Schemas['CorrelationFlowGraphDto'];
export type LogCorrelationResultDto = Schemas['LogCorrelationResultDto'];

export interface LogTimeRangeFilter {
  fromUtc?: string;
  toUtc?: string;
  page?: number;
  pageSize?: number;
  cursor?: string;
}

export interface AccessLogListParams extends LogTimeRangeFilter {
  method?: string;
  path?: string;
  statusCode?: number;
  isSlow?: boolean;
  actorId?: string;
  sessionId?: string;
  clientIp?: string;
  traceId?: string;
}

export interface OperationLogListParams extends LogTimeRangeFilter {
  action?: string;
  moduleKey?: string;
  traceId?: string;
  actorId?: string;
  actorName?: string;
  resourceType?: string;
  resourceId?: string;
  outcome?: string;
  clientIp?: string;
  sessionId?: string;
  keyword?: string;
}

export interface AuthLogListParams extends LogTimeRangeFilter {
  userName?: string;
  eventType?: string;
  isSuccess?: boolean;
  actorId?: string;
  sessionId?: string;
  clientIp?: string;
  traceId?: string;
}

export interface ExceptionLogListParams extends LogTimeRangeFilter {
  source?: string;
  severity?: string;
  exceptionType?: string;
  keyword?: string;
  traceId?: string;
  actorId?: string;
  clientIp?: string;
}

export interface DataChangeLogListParams extends LogTimeRangeFilter {
  entityType?: string;
  tableName?: string;
  entityId?: string;
  operation?: string;
  traceId?: string;
  actorId?: string;
  clientIp?: string;
}

export interface FieldChangeLogListParams extends LogTimeRangeFilter {
  changeLogId?: string;
  entityType?: string;
  entityId?: string;
  fieldName?: string;
  operation?: string;
  traceId?: string;
  actorId?: string;
}

export interface PermissionChangeLogListParams extends LogTimeRangeFilter {
  changeCategory?: string;
  operation?: string;
  targetType?: string;
  targetId?: string;
  permissionCode?: string;
  traceId?: string;
  actorId?: string;
}

export interface PolicyHitLogListParams extends LogTimeRangeFilter {
  policyType?: string;
  decision?: string;
  dataScopeType?: string;
  policyName?: string;
  traceId?: string;
  actorId?: string;
  clientIp?: string;
}

export interface OutboundHttpLogListParams extends LogTimeRangeFilter {
  clientName?: string;
  targetHost?: string;
  statusCode?: number;
  isSuccess?: boolean;
  traceId?: string;
  actorId?: string;
}

export interface SystemEventLogListParams extends LogTimeRangeFilter {
  eventCategory?: string;
  eventName?: string;
  direction?: string;
  status?: string;
  keyword?: string;
  traceId?: string;
  actorId?: string;
}

export interface LogCorrelationParams {
  traceId?: string;
  userId?: string;
  sessionId?: string;
  clientIp?: string;
  fromUtc?: string;
  toUtc?: string;
  limit?: number;
}

export interface CorrelationTarget {
  traceId?: string;
  userId?: string;
  sessionId?: string;
  clientIp?: string;
}
