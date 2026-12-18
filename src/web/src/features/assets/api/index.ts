import { openapiClient, unwrapOpenApi } from '@/api/openapiClient';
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
    unwrapOpenApi<PagedResult<AssetSummaryDto>>(
      openapiClient.GET('/api/v1/assets', {
        params: {
          query: {
            keyword: params.keyword,
            isActive: params.isActive,
            page: params.page,
            pageSize: params.pageSize,
          },
        },
        signal,
      }),
      'GET',
    ),

  getById: (id: string, signal?: AbortSignal) =>
    unwrapOpenApi<AssetDetailDto>(
      openapiClient.GET('/api/v1/assets/{id}', {
        params: { path: { id } },
        signal,
      }),
      'GET',
    ),

  create: (body: CreateAssetRequest) =>
    unwrapOpenApi<AssetDetailDto>(
      openapiClient.POST('/api/v1/assets', {
        body,
      }),
      'POST',
    ),

  update: (id: string, body: UpdateAssetRequest) =>
    unwrapOpenApi<AssetDetailDto>(
      openapiClient.PUT('/api/v1/assets/{id}', {
        params: { path: { id } },
        body,
      }),
      'PUT',
    ),

  deactivate: (id: string, body: DeactivateAssetRequest) =>
    unwrapOpenApi<AssetDetailDto>(
      openapiClient.POST('/api/v1/assets/{id}/deactivate', {
        params: { path: { id } },
        body,
      }),
      'POST',
    ),

  delete: (id: string, rowVersion: string) =>
    unwrapOpenApi<void>(
      openapiClient.DELETE('/api/v1/assets/{id}', {
        params: { path: { id }, query: { rowVersion } },
      }),
      'DELETE',
    ),
};
