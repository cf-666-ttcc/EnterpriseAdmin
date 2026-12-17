export type ScheduleKind = 'Cron' | 'OneShot';
export type ScheduleExecutionIdentity = 'Owner' | 'SystemMaintenance';
export type ScheduleOverlapPolicy = 'Skip' | 'Allow';
export type ScheduleMisfirePolicy = 'Skip' | 'CoalesceOnce' | 'Expire';
export type ScheduleStatus = 'Active' | 'Paused' | 'Completed' | 'Expired';
export type ScheduleRunTriggerType = 'Scheduled' | 'Manual' | 'Retry';
export type ScheduleRunStatus = 'Pending' | 'Running' | 'Succeeded' | 'Failed' | 'Skipped' | 'Expired';

export interface SchedulableJobCatalogItem {
  jobType: string;
  displayName: string;
  moduleKey: string;
  currentPayloadVersion: number;
  supportedPayloadVersions: number[];
  executionIdentity: ScheduleExecutionIdentity;
  defaultMisfirePolicy: ScheduleMisfirePolicy;
  supportsOverlap: boolean;
  allowManualCreate: boolean;
  description?: string | null;
}

export interface JobScheduleDto {
  id: string;
  name: string;
  jobType: string;
  payloadVersion: number;
  payloadJson: string;
  scheduleKind: ScheduleKind;
  cronExpression?: string | null;
  oneShotAtUtc?: string | null;
  timezone: string;
  ownerId: string;
  ownerName?: string | null;
  ownerActive?: boolean;
  executionIdentity: ScheduleExecutionIdentity;
  overlapPolicy: ScheduleOverlapPolicy;
  misfirePolicy: ScheduleMisfirePolicy;
  status: ScheduleStatus;
  pauseReason?: string | null;
  needsHandover: boolean;
  nextRunAtUtc?: string | null;
  lastRunAtUtc?: string | null;
  lastRunStatus?: string | null;
  sourceModuleKey: string;
  sourceResourceType?: string | null;
  sourceResourceId?: string | null;
  expiresAtUtc?: string | null;
  rowVersion: string;
  createdAtUtc: string;
  updatedAtUtc: string;
}

export interface ScheduleListQuery {
  page?: number;
  pageSize?: number;
  status?: ScheduleStatus | '';
  jobType?: string;
  needsHandover?: boolean;
  keyword?: string;
}

export interface SchedulePreviewInput {
  scheduleKind: ScheduleKind;
  cronExpression?: string | null;
  oneShotAtUtc?: string | null;
  timezone: string;
  count?: number;
}

export interface SchedulePreviewOccurrence {
  scheduledAtUtc: string;
  localTime: string;
  kind?: string | null;
  note?: string | null;
}

export interface SchedulePreviewDto {
  timezone: string;
  description?: string | null;
  descriptionEn?: string | null;
  occurrences: SchedulePreviewOccurrence[];
  skippedSlots?: SchedulePreviewOccurrence[];
  dstNotes?: string[];
}

export interface CreateScheduleInput {
  name: string;
  jobType: string;
  payloadVersion?: number;
  payloadJson?: string;
  scheduleKind: ScheduleKind;
  cronExpression?: string | null;
  oneShotAtUtc?: string | null;
  timezone: string;
  ownerId?: string | null;
  overlapPolicy?: ScheduleOverlapPolicy;
  misfirePolicy?: ScheduleMisfirePolicy;
  expiresAtUtc?: string | null;
}

export interface UpdateScheduleInput {
  rowVersion: string;
  name?: string;
  payloadVersion?: number;
  payloadJson?: string;
  scheduleKind?: ScheduleKind;
  cronExpression?: string | null;
  oneShotAtUtc?: string | null;
  timezone?: string;
  overlapPolicy?: ScheduleOverlapPolicy;
  misfirePolicy?: ScheduleMisfirePolicy;
  expiresAtUtc?: string | null;
}

export interface PauseScheduleInput {
  rowVersion: string;
  reason?: string;
}

export interface ResumeScheduleInput {
  rowVersion: string;
}

export interface HandoverScheduleInput {
  rowVersion: string;
  newOwnerId: string;
  reason?: string;
}

export interface ManualRunScheduleInput {
  requestKey?: string;
}

export interface ScheduleRunDto {
  id: string;
  scheduleId: string;
  triggerType: ScheduleRunTriggerType;
  scheduledAtUtc?: string | null;
  requestKey?: string | null;
  status: ScheduleRunStatus;
  skipReason?: string | null;
  jobId?: string | null;
  payloadVersion: number;
  attempts: number;
  startedAtUtc?: string | null;
  finishedAtUtc?: string | null;
  errorMessage?: string | null;
  triggeredById?: string | null;
  triggeredByName?: string | null;
  correlationId?: string | null;
  retryOfRunId?: string | null;
  createdAtUtc: string;
  updatedAtUtc: string;
  canRetry: boolean;
  canDownloadResult: boolean;
}
