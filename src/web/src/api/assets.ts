import { apiRequest } from './client';
import type { PagedResult } from './types';

export interface AssetSummaryDto {
  id: string;
  assetCode: string;
  name: string;
  category: string;
  departmentId: string;
  departmentName: string;
  ownerUserId: string;
  isActive: boolean;
  rowVersion: string;
  updatedAtUtc: string;
}

export interface AssetDetailDto extends AssetSummaryDto {
  notes?: string | null;
  createdAtUtc: string;
}

export interface CreateAssetRequest {
  assetCode: string;
  name: string;
  category: string;
  departmentId?: string;
  notes?: string;
}

export interface UpdateAssetRequest {
  name: string;
  category: string;
  notes?: string;
  rowVersion: string;
}

export interface DeactivateAssetRequest {
  rowVersion: string;
  reason?: string;
}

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
    apiRequest<AssetDetailDto>('/api/v1/assets', { method: 'POST', body: JSON.stringify(body) }),
  update: (id: string, body: UpdateAssetRequest) =>
    apiRequest<AssetDetailDto>(`/api/v1/assets/${id}`, { method: 'PUT', body: JSON.stringify(body) }),
  deactivate: (id: string, body: DeactivateAssetRequest) =>
    apiRequest<AssetDetailDto>(`/api/v1/assets/${id}/deactivate`, {
      method: 'POST',
      body: JSON.stringify(body),
    }),
};
