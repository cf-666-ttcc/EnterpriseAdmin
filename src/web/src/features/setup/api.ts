import { openapiClient, unwrapOpenApi } from '@/api/openapiClient';
import type {
  CompleteSetupInput,
  CompleteSetupResultDto,
  SetupPreflightDto,
  SetupStatusDto,
} from './types';

export const setupKeys = {
  status: ['setup', 'status'] as const,
};

export const setupApi = {
  getStatus: (signal?: AbortSignal) =>
    unwrapOpenApi<SetupStatusDto>(
      openapiClient.GET('/api/v1/setup/status', { signal }),
      'GET',
      { suppressUnauthorizedHandler: true, suppressGlobalError: true },
    ),

  preflight: (setupToken?: string, signal?: AbortSignal) =>
    unwrapOpenApi<SetupPreflightDto>(
      openapiClient.GET('/api/v1/setup/preflight', {
        headers: setupToken ? { 'X-Setup-Token': setupToken } : undefined,
        signal,
      }),
      'GET',
      { suppressUnauthorizedHandler: true, suppressGlobalError: true },
    ),

  complete: (input: CompleteSetupInput, setupToken?: string) =>
    unwrapOpenApi<CompleteSetupResultDto>(
      openapiClient.POST('/api/v1/setup/complete', {
        headers: setupToken ? { 'X-Setup-Token': setupToken } : undefined,
        body: input,
      }),
      'POST',
      { suppressUnauthorizedHandler: true, suppressGlobalError: true },
    ),
};
