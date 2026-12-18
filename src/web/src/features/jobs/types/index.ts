import type { components } from '@openapi-schema';

type Schemas = components['schemas'];

export type EnqueuedJobResponse = Schemas['EnqueuedJobResponse'];
export type JobEnqueuedResponse = EnqueuedJobResponse;

export type BackgroundJobDto = Schemas['BackgroundJobDto'];
export type JobStatus = BackgroundJobDto['status'];

export type RecurringTaskTemplateDto = Schemas['RecurringTaskTemplateDto'];
export type RecurringTaskDto = Schemas['RecurringTaskDto'];
export type CreateRecurringTaskRequest = Schemas['CreateRecurringTaskRequest'];
export type UpdateRecurringTaskRequest = Schemas['UpdateRecurringTaskRequest'];

export interface JobsListQuery {
  page?: number;
  pageSize?: number;
  jobType?: string;
  status?: JobStatus | '';
  fromUtc?: string;
  toUtc?: string;
}

export interface RecurringTasksListQuery {
  page?: number;
  pageSize?: number;
  keyword?: string;
  templateKey?: string;
  isEnabled?: boolean;
}
