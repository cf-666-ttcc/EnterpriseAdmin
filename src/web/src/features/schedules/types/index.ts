import type { components } from '@openapi-schema';

type Schemas = components['schemas'];

export type SchedulableJobCatalogItem = Schemas['SchedulableJobCatalogItemDto'];
export type JobScheduleDto = Schemas['JobScheduleDto'];
export type ScheduleRunDto = Schemas['ScheduleRunDto'];

export type ScheduleKind = JobScheduleDto['scheduleKind'];
export type ScheduleExecutionIdentity = JobScheduleDto['executionIdentity'];
export type ScheduleOverlapPolicy = JobScheduleDto['overlapPolicy'];
export type ScheduleMisfirePolicy = JobScheduleDto['misfirePolicy'];
export type ScheduleStatus = JobScheduleDto['status'];
export type ScheduleRunTriggerType = ScheduleRunDto['triggerType'];
export type ScheduleRunStatus = ScheduleRunDto['status'];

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

export type SchedulePreviewOccurrence = Schemas['SchedulePreviewOccurrenceDto'];
export type SchedulePreviewDto = Schemas['SchedulePreviewDto'];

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

export type ResumeScheduleInput = Schemas['ResumeScheduleRequest'];

export interface HandoverScheduleInput {
  rowVersion: string;
  newOwnerId: string;
  reason?: string;
}

export type ManualRunScheduleInput = Schemas['ManualRunScheduleRequest'];
