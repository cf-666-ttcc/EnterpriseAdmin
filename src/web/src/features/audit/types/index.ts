import type { components } from '@openapi-schema';

export type AuditEventDto = components['schemas']['AuditEventDto'];

export interface AuditEventListParams {
  page?: number;
  pageSize?: number;
  action?: string;
  traceId?: string;
  actorId?: string;
  actorName?: string;
  resourceType?: string;
  resourceId?: string;
  outcome?: string;
  clientIp?: string;
  fromUtc?: string;
  toUtc?: string;
}

export interface ExportAuditEventsInput {
  action?: string | null;
  traceId?: string | null;
  actorId?: string | null;
  actorName?: string | null;
  resourceType?: string | null;
  resourceId?: string | null;
  outcome?: string | null;
  clientIp?: string | null;
  fromUtc?: string | null;
  toUtc?: string | null;
}

export type LoginLogDto = components['schemas']['LoginLogDto'];
export type LoginLogTopItemDto = components['schemas']['LoginLogTopItemDto'];
export type LoginLogSummaryDto = components['schemas']['LoginLogSummaryDto'];

export interface LoginLogListParams {
  page?: number;
  pageSize?: number;
  userName?: string;
  userId?: string;
  eventType?: string;
  clientIp?: string;
  fromUtc?: string;
  toUtc?: string;
}

export const AUDIT_REFERENCE_TYPES = [
  'auditEvent',
  'traceId',
  'backgroundJob',
  'transferBatch',
  'announcement',
  'announcementScheduleRun',
] as const;

export type AuditReferenceType = (typeof AUDIT_REFERENCE_TYPES)[number];

export function isAuditReferenceType(value: string | null | undefined): value is AuditReferenceType {
  return Boolean(value && (AUDIT_REFERENCE_TYPES as readonly string[]).includes(value));
}

export interface AuditCorrelationSummaryDto {
  chainType: 'None' | 'PositionImport' | 'Announcement' | 'BackgroundJob' | string;
  correlationStatus: 'Linked' | 'Unrecorded' | string;
  primaryResourceType: string | null;
  primaryResourceId: string | null;
  jobId: string | null;
  scheduleRunId: string | null;
}

export interface JobExecutionAttemptDto {
  executionId: string;
  retryGeneration: number;
  attemptNumber: number;
  triggerKind: 'Initial' | 'AutoRetry' | 'ManualRetry' | string;
  triggeredById: string | null;
  hangfireJobId: string | null;
  status: 'Running' | 'Succeeded' | 'Failed' | string;
  traceId: string;
  resultFileId: string | null;
  errorCode: string | null;
  errorSummary: string | null;
  startedAtUtc: string;
  finishedAtUtc: string | null;
}

export interface JobResultFileEntryDto {
  exists: boolean;
  fileId: string | null;
  status: 'Available' | 'Restricted' | 'Expired' | 'Unavailable' | 'NotGenerated' | 'ModuleDisabled' | string;
  canDownload: boolean;
  downloadUrl: string | null;
  fileName: string | null;
  expiresAtUtc: string | null;
}

export interface JobTraceDto {
  jobId: string;
  jobType: string;
  status: 'Pending' | 'Running' | 'Succeeded' | 'Failed' | string;
  progress: number;
  retryGeneration: number;
  correlationId: string | null;
  hangfireJobId: string | null;
  errorSummary: string | null;
  createdAtUtc: string;
  updatedAtUtc: string;
  isOwnerViewer: boolean;
  canOpenJob: boolean;
  resultFile: JobResultFileEntryDto;
  attempts: JobExecutionAttemptDto[];
}

export interface PositionImportBatchSummaryDto {
  fileName: string;
  templateVersion: string;
  totalRows: number;
  validRows: number;
  invalidRows: number;
  writtenRows: number;
  expiresAtUtc: string;
  completedAtUtc: string | null;
}

export interface PositionImportTraceDto {
  batchId: string | null;
  linkStatus: 'Linked' | 'Unrecorded' | 'BatchNotFound' | string;
  enqueueOutcome: 'Confirmed' | 'PreviewOnly' | 'Unrecorded' | string;
  businessOutcome: 'NotEnqueued' | 'EnqueuedPending' | 'Running' | 'Succeeded' | 'Failed' | 'Unrecorded' | string;
  batchAccessStatus: 'Authorized' | 'Restricted' | 'ModuleDisabled' | 'Unavailable' | string;
  batchDetail: PositionImportBatchSummaryDto | null;
  importJob: JobTraceDto | null;
  errorReportJob: JobTraceDto | null;
  resultFile: JobResultFileEntryDto;
  errorReportFile: JobResultFileEntryDto;
}

export interface AnnouncementScheduleRunTraceDto {
  scheduleRunId: string;
  scheduledVersion: string;
  publishedVersion: string | null;
  status: 'PendingDue' | 'Published' | 'Failed' | 'Expired' | 'Cancelled' | string;
  scheduledAtUtc: string;
  timezone: string;
  expiresAtUtc: string | null;
  hangfireJobId: string | null;
  scheduleTraceId: string;
  executionTraceId: string | null;
  deliveryJobId: string | null;
  recipientCount: number | null;
  failureCode: string | null;
  failureSummary: string | null;
  createdAtUtc: string;
  executedAtUtc: string | null;
  cancelledAtUtc: string | null;
}

export interface AnnouncementDeliverySummaryDto {
  totalRecipients: number;
  deliveredCount: number;
  readCount: number;
  acknowledgedCount: number;
  isScopedPartial: boolean;
}

export interface AnnouncementAuthorizedContentDto {
  title: string;
  summary: string | null;
  body: string;
  requireAcknowledgement: boolean;
  attachmentCount: number;
}

export interface AnnouncementAttachmentEntryDto {
  fileId: string;
  fileName: string;
  downloadUrl: string;
}

export interface AnnouncementTraceDto {
  announcementId: string | null;
  targetVersion: string | null;
  linkStatus: 'Linked' | 'Unrecorded' | 'AnnouncementNotFound' | string;
  lifecycleStatus:
    | 'Draft'
    | 'ScheduledPending'
    | 'Published'
    | 'Withdrawn'
    | 'PublishFailed'
    | 'Expired'
    | 'ScheduleCancelled'
    | 'Unrecorded'
    | string;
  publishedAtUtc: string | null;
  withdrawnAtUtc: string | null;
  scheduledAtUtc: string | null;
  scheduleTimezone: string | null;
  scheduledCancelledAtUtc: string | null;
  publishFailedAtUtc: string | null;
  publishFailureSummary: string | null;
  contentAccessStatus: 'Authorized' | 'Restricted' | 'ModuleDisabled' | 'Unavailable' | string;
  content: AnnouncementAuthorizedContentDto | null;
  receiptsAccessStatus: 'Authorized' | 'Restricted' | 'ModuleDisabled' | 'NotPublished' | 'Unavailable' | string;
  deliverySummary: AnnouncementDeliverySummaryDto | null;
  canOpenManagement: boolean;
  canOpenPersonal: boolean;
  accessibleAttachments: AnnouncementAttachmentEntryDto[];
  scheduleRuns: AnnouncementScheduleRunTraceDto[];
  deliveryJob: JobTraceDto | null;
}

export interface AuditEventDetailDto {
  event: AuditEventDto;
  correlation: AuditCorrelationSummaryDto;
  relatedEvents: AuditEventDto[];
  positionImport?: PositionImportTraceDto | null;
  announcement?: AnnouncementTraceDto | null;
  backgroundJob?: JobTraceDto | null;
}

// Structured Logging Center DTOs (generated via OpenAPI)
export type LogTopCountDto = components['schemas']['LogTopCountDto'];
export type ExceptionLogDto = components['schemas']['ExceptionLogDto'];
export type ExceptionLogSummaryDto = components['schemas']['ExceptionLogSummaryDto'];
export type DataDiffLogDto = components['schemas']['DataDiffLogDto'];
export type RequestLogDto = components['schemas']['RequestLogDto'];
export type RequestLogSummaryDto = components['schemas']['RequestLogSummaryDto'];
export type MessageLogDto = components['schemas']['MessageLogDto'];
export type MessageLogSummaryDto = components['schemas']['MessageLogSummaryDto'];
export type EventLogDto = components['schemas']['EventLogDto'];
export type EventLogSummaryDto = components['schemas']['EventLogSummaryDto'];
export type FileLogDto = components['schemas']['FileLogDto'];
export type FileLogSummaryDto = components['schemas']['FileLogSummaryDto'];
export type TraceTimelineEntryDto = components['schemas']['TraceTimelineEntryDto'];
export type TraceTimelineDto = components['schemas']['TraceTimelineDto'];

export interface ExceptionLogListParams {
  page?: number;
  pageSize?: number;
  source?: string;
  severity?: string;
  exceptionType?: string;
  requestPath?: string;
  statusCode?: number;
  traceId?: string;
  fromUtc?: string;
  toUtc?: string;
}

export interface DiffLogListParams {
  page?: number;
  pageSize?: number;
  entityType?: string;
  tableName?: string;
  entityId?: string;
  operation?: string;
  actorName?: string;
  traceId?: string;
  fromUtc?: string;
  toUtc?: string;
}

export interface RequestLogListParams {
  page?: number;
  pageSize?: number;
  httpMethod?: string;
  requestPath?: string;
  statusCode?: number;
  statusClass?: string;
  isSlow?: boolean;
  actorName?: string;
  clientIp?: string;
  traceId?: string;
  fromUtc?: string;
  toUtc?: string;
}

export interface MessageLogListParams {
  page?: number;
  pageSize?: number;
  channel?: string;
  category?: string;
  status?: string;
  recipientName?: string;
  traceId?: string;
  fromUtc?: string;
  toUtc?: string;
}

export interface EventLogListParams {
  page?: number;
  pageSize?: number;
  eventType?: string;
  eventName?: string;
  direction?: string;
  status?: string;
  sourceModule?: string;
  traceId?: string;
  fromUtc?: string;
  toUtc?: string;
}

export interface FileLogListParams {
  page?: number;
  pageSize?: number;
  action?: string;
  outcome?: string;
  fileName?: string;
  purpose?: string;
  actorName?: string;
  traceId?: string;
  fromUtc?: string;
  toUtc?: string;
}
