import type { components } from '@openapi-schema';

type Schemas = components['schemas'];

export type EnqueuedJobResponse = Schemas['EnqueuedJobResponse'];
export type JobEnqueuedResponse = EnqueuedJobResponse;

export type BackgroundJobDto = Schemas['BackgroundJobDto'];
export type JobStatus = BackgroundJobDto['status'];

export interface JobsListQuery {
  page?: number;
  pageSize?: number;
  jobType?: string;
  status?: JobStatus | '';
  fromUtc?: string;
  toUtc?: string;
}
