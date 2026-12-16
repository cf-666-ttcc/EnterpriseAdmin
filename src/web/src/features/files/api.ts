import { apiRequest } from '@/api/client';
import type { PagedResult } from '@/api/types';
import type { StoredFileDto } from '@/features/profile/types';
import type {
  FileListItemDto,
  FileListParams,
  FilePurposesResponseDto,
  FileStorageStatsDto,
} from './types';

export const filesApi = {
  getPurposes: (signal?: AbortSignal) =>
    apiRequest<FilePurposesResponseDto>('/api/v1/files/purposes', { signal }),

  getStats: (signal?: AbortSignal) =>
    apiRequest<FileStorageStatsDto>('/api/v1/files/stats', { signal }),

  listMine: (params: FileListParams, signal?: AbortSignal) =>
    apiRequest<PagedResult<FileListItemDto>>('/api/v1/files', {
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
      signal,
    }),

  upload: (file: File, purpose = 'general') => {
    const formData = new FormData();
    formData.append('file', file);
    return apiRequest<StoredFileDto>('/api/v1/files', {
      method: 'POST',
      query: { purpose },
      body: formData,
      suppressGlobalError: true,
    });
  },

  deleteMine: (id: string) =>
    apiRequest<void>(`/api/v1/files/${encodeURIComponent(id)}`, {
      method: 'DELETE',
    }),

  restoreMine: (id: string) =>
    apiRequest<FileListItemDto>(`/api/v1/files/${encodeURIComponent(id)}/restore`, {
      method: 'POST',
    }),

  previewUrl: (id: string) => `/api/v1/files/${encodeURIComponent(id)}/preview`,
  downloadUrl: (id: string) => `/api/v1/files/${encodeURIComponent(id)}/download`,
};
