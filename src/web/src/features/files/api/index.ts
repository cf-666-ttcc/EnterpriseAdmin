import {
  createFileUploadBodySerializer,
  openapiClient,
  unwrapOpenApi,
} from '@/api/openapiClient';
import type { PagedResult } from '@/api/types';
import type { StoredFileDto } from '@/features/profile/types';
import type {
  FileListItemDto,
  FileListParams,
  FilePurposesResponseDto,
  FileStorageStatsDto,
} from '../types';

export const filesApi = {
  getPurposes: (signal?: AbortSignal) =>
    unwrapOpenApi<FilePurposesResponseDto>(
      openapiClient.GET('/api/v1/files/purposes', { signal }),
      'GET',
    ),

  getStats: (signal?: AbortSignal) =>
    unwrapOpenApi<FileStorageStatsDto>(
      openapiClient.GET('/api/v1/files/stats', { signal }),
      'GET',
    ),

  listMine: (params: FileListParams, signal?: AbortSignal) =>
    unwrapOpenApi<PagedResult<FileListItemDto>>(
      openapiClient.GET('/api/v1/files', {
        params: {
          query: {
            page: params.page ?? 1,
            pageSize: params.pageSize ?? 20,
            keyword: params.keyword,
            purpose: params.purpose,
            contentType: params.contentType,
            status: params.status,
            minSizeBytes: params.minSizeBytes,
            maxSizeBytes: params.maxSizeBytes,
            fromUtc: params.fromUtc,
            toUtc: params.toUtc,
          },
        },
        signal,
      }),
      'GET',
    ),

  upload: (file: File, purpose = 'general') =>
    unwrapOpenApi<StoredFileDto>(
      openapiClient.POST('/api/v1/files', {
        params: { query: { purpose } },
        body: { file: file as unknown as string },
        bodySerializer: createFileUploadBodySerializer(file),
      }),
      'POST',
    ),

  deleteMine: (id: string) =>
    unwrapOpenApi<void>(
      openapiClient.DELETE('/api/v1/files/{id}', {
        params: { path: { id } },
      }),
      'DELETE',
    ),

  restoreMine: (id: string) =>
    unwrapOpenApi<FileListItemDto>(
      openapiClient.POST('/api/v1/files/{id}/restore', {
        params: { path: { id } },
      }),
      'POST',
    ),

  previewUrl: (id: string) => `/api/v1/files/${encodeURIComponent(id)}/preview`,
  downloadUrl: (id: string) => `/api/v1/files/${encodeURIComponent(id)}/download`,
};
