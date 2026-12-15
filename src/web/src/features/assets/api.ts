import { apiRequest } from '@/api/client';
import type { PagedResult } from '@/api/types';
import type { components } from '@/api/openapi.generated';

export type AssetSummaryDto = components['schemas']['AssetSummaryDto'];
export type AssetDetailDto = components['schemas']['AssetDetailDto'];
export type CreateAssetRequest = components['schemas']['CreateAssetRequest'];
export type UpdateAssetRequest = components['schemas']['UpdateAssetRequest'];
export type DeactivateAssetRequest = components['schemas']['DeactivateAssetRequest'];

export const assetsApi = {
  list: (params: { keyword?: string; isActive?: boolean; page?: number; pageSize?: number } = {}) => {
    const query = new URLSearchParams();
    if (params.keyword) query.set('keyword', params.keyword);
    if (params.isActive !== undefined) query.set('isActive', String(params.isActive));
    if (params.page) query.set('page', String(params.page));
    if (params.pageSize) query.set('pageSize', String(params.pageSize));
    const qs = query.toString();
    return apiRequest<PagedResult<AssetSummaryDto>>(`/api/v1/assets${qs ? `?${qs}` : ''}`);
  },
  getById: (id: string) => apiRequest<AssetDetailDto>(`/api/v1/assets/${id}`),
  create: (body: CreateAssetRequest) =>
    apiRequest<AssetDetailDto>('/api/v1/assets', { method: 'POST', body }),
  update: (id: string, body: UpdateAssetRequest) =>
    apiRequest<AssetDetailDto>(`/api/v1/assets/${id}`, { method: 'PUT', body }),
  deactivate: (id: string, body: DeactivateAssetRequest) =>
    apiRequest<AssetDetailDto>(`/api/v1/assets/${id}/deactivate`, {
      method: 'POST',
      body,
    }),
  delete: (id: string, rowVersion: string) =>
    apiRequest<void>(`/api/v1/assets/${encodeURIComponent(id)}`, {
      method: 'DELETE',
      query: { rowVersion },
    }),
};
