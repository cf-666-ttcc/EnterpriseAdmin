import type { components } from '@openapi-schema';

type Schemas = components['schemas'];

export type FilePurposeSpecDto = Schemas['FilePurposeSpecDto'];
export type FilePurposesResponseDto = Schemas['FilePurposesResponseDto'];
export type FileLinkSummaryDto = Schemas['FileLinkSummaryDto'];
export type FileListItemDto = Schemas['FileListItemDto'];
export type FileStorageStatsDto = Schemas['FileStorageStatsDto'];

export interface FileListParams {
  page?: number;
  pageSize?: number;
  keyword?: string;
  purpose?: string;
  contentType?: string;
  status?: string;
  minSizeBytes?: number;
  maxSizeBytes?: number;
  fromUtc?: string;
  toUtc?: string;
}
