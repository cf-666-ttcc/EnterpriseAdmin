import type { components } from '@openapi-schema';

export type EnqueuedJobResponse = components['schemas']['EnqueuedJobResponse'];

export type JobStatus = 'Pending' | 'Running' | 'Succeeded' | 'Failed';

export interface BackgroundJobDto {
  id: string;
  jobType: string;
  status: JobStatus;
  progress: number;
  attempts: number;
  maxAttempts: number;
  resultFileId?: string | null;
  errorMessage?: string | null;
  createdAtUtc: string;
  updatedAtUtc: string;
  canRetry: boolean;
  canDownloadResult: boolean;
}

export interface JobEnqueuedResponse {
  jobId: string;
  statusUrl: string;
}

export interface JobsListQuery {
  page?: number;
  pageSize?: number;
  jobType?: string;
  status?: JobStatus | '';
  fromUtc?: string;
  toUtc?: string;
}
