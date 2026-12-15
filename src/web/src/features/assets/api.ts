import { apiRequest } from '@/api/client';
import type { PagedResult } from '@/api/types';
import type { components } from '@/api/openapi.generated';

export type AssetSummaryDto = components['schemas']['AssetSummaryDto'];
export type AssetDetailDto = components['schemas']['AssetDetailDto'];
export type CreateAssetRequest = components['schemas']['CreateAssetRequest'];
export type UpdateAssetRequest = components['schemas']['UpdateAssetRequest'];
export type DeactivateAssetRequest = components['schemas']['DeactivateAssetRequest'];

export const assetsApi = {
  list: (
    params: { keyword?: string; isActive?: boolean; page?: number; pageSize?: number } = {},
    signal?: AbortSignal,
  ) =>
    apiRequest<PagedResult<AssetSummaryDto>>('/api/v1/assets', {
      query: {
        keyword: params.keyword,
        isActive: params.isActive,
        page: params.page,
        pageSize: params.pageSize,
      },
      signal,
    }),
  getById: (id: string, signal?: AbortSignal) =>
    apiRequest<AssetDetailDto>(`/api/v1/assets/${encodeURIComponent(id)}`, { signal }),
  create: (body: CreateAssetRequest) =>
    apiRequest<AssetDetailDto>('/api/v1/assets', {
      method: 'POST',
      body,
      suppressValidationError: true,
    }),
  update: (id: string, body: UpdateAssetRequest) =>
    apiRequest<AssetDetailDto>(`/api/v1/assets/${encodeURIComponent(id)}`, {
      method: 'PUT',
      body,
      suppressValidationError: true,
    }),
  deactivate: (id: string, body: DeactivateAssetRequest) =>
    apiRequest<AssetDetailDto>(`/api/v1/assets/${encodeURIComponent(id)}/deactivate`, {
      method: 'POST',
      body,
    }),
  delete: (id: string, rowVersion: string) =>
    apiRequest<void>(`/api/v1/assets/${encodeURIComponent(id)}`, {
      method: 'DELETE',
      query: { rowVersion },
    }),
};
