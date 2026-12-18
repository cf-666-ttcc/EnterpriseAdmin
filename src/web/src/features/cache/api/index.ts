import { openapiClient, unwrapOpenApi } from '@/api/openapiClient';
import type {
  CacheOperationResultDto,
  CacheOverviewDto,
  CacheRegionPreviewDto,
  EvictCacheTargetRequest,
} from '../types';

export const cacheApi = {
  getOverview: (signal?: AbortSignal) =>
    unwrapOpenApi<CacheOverviewDto>(
      openapiClient.GET('/api/v1/cache/overview', { signal }),
      'GET',
    ),

  previewRegion: (regionKey: string, signal?: AbortSignal) =>
    unwrapOpenApi<CacheRegionPreviewDto>(
      openapiClient.GET('/api/v1/cache/regions/{regionKey}/preview', {
        params: { path: { regionKey } },
        signal,
      }),
      'GET',
    ),

  evictRegion: (regionKey: string) =>
    unwrapOpenApi<CacheOperationResultDto>(
      openapiClient.POST('/api/v1/cache/regions/{regionKey}/evict', {
        params: { path: { regionKey } },
      }),
      'POST',
    ),

  evictTarget: (regionKey: string, input: EvictCacheTargetRequest) =>
    unwrapOpenApi<CacheOperationResultDto>(
      openapiClient.POST('/api/v1/cache/regions/{regionKey}/evict-target', {
        params: { path: { regionKey } },
        body: input,
      }),
      'POST',
    ),

  warmupRegion: (regionKey: string) =>
    unwrapOpenApi<CacheOperationResultDto>(
      openapiClient.POST('/api/v1/cache/regions/{regionKey}/warmup', {
        params: { path: { regionKey } },
      }),
      'POST',
    ),

  evictAll: () =>
    unwrapOpenApi<CacheOperationResultDto>(
      openapiClient.POST('/api/v1/cache/evict-all'),
      'POST',
    ),

  warmupAll: () =>
    unwrapOpenApi<CacheOperationResultDto>(
      openapiClient.POST('/api/v1/cache/warmup-all'),
      'POST',
    ),
};
