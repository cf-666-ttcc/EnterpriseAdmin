import { openapiClient, unwrapOpenApi } from '@/api/openapiClient';
import type {
  ModuleAgentPolicyDto,
  ModuleStateChangePreviewDto,
  ModuleStatusDto,
  PreviewModuleStateInput,
  UpdateModuleAgentPolicyInput,
  UpdateModuleStateInput,
} from '../types';

export const modulesApi = {
  list: (signal?: AbortSignal) =>
    unwrapOpenApi<ModuleStatusDto[]>(
      openapiClient.GET('/api/v1/modules', { signal }),
      'GET',
    ),

  preview: (key: string, input: PreviewModuleStateInput) =>
    unwrapOpenApi<ModuleStateChangePreviewDto>(
      openapiClient.POST('/api/v1/modules/{key}/preview', {
        params: { path: { key } },
        body: input,
      }),
      'POST',
    ),

  updateState: (key: string, input: UpdateModuleStateInput) =>
    unwrapOpenApi<ModuleStatusDto>(
      openapiClient.PUT('/api/v1/modules/{key}/state', {
        params: { path: { key } },
        body: input,
      }),
      'PUT',
    ),

  getAgentPolicy: (key: string, signal?: AbortSignal) =>
    unwrapOpenApi<ModuleAgentPolicyDto>(
      openapiClient.GET('/api/v1/modules/{key}/agent-policy', {
        params: { path: { key } },
        signal,
      }),
      'GET',
    ),

  updateAgentPolicy: (key: string, input: UpdateModuleAgentPolicyInput) =>
    unwrapOpenApi<ModuleAgentPolicyDto>(
      openapiClient.PUT('/api/v1/modules/{key}/agent-policy', {
        params: { path: { key } },
        body: input,
      }),
      'PUT',
    ),
};
