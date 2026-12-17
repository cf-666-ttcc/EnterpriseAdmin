import { apiRequest } from '@/api/client';
import type {
  ModuleStateChangePreviewDto,
  ModuleStatusDto,
  PreviewModuleStateInput,
  UpdateModuleStateInput,
} from './types';

const moduleUrl = (key: string) => `/api/v1/modules/${encodeURIComponent(key)}`;

export const modulesApi = {
  list: (signal?: AbortSignal) =>
    apiRequest<ModuleStatusDto[]>('/api/v1/modules', { signal }),

  preview: (key: string, input: PreviewModuleStateInput) =>
    apiRequest<ModuleStateChangePreviewDto>(`${moduleUrl(key)}/preview`, {
      method: 'POST',
      body: input,
      suppressValidationError: true,
    }),

  updateState: (key: string, input: UpdateModuleStateInput) =>
    apiRequest<ModuleStatusDto>(`${moduleUrl(key)}/state`, {
      method: 'PUT',
      body: input,
      suppressValidationError: true,
    }),
};
