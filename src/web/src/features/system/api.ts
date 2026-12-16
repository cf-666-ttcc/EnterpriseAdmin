import { apiRequest } from '@/api/client';
import type {
  CreateDictionaryTypeInput,
  DictionaryItemDto,
  DictionaryTypeDto,
  SiteDefaultsDto,
  SystemSettingDto,
  UpdateDictionaryItemInput,
  UpdateSystemSettingsInput,
  UpsertDictionaryItemInput,
} from './types';

export const systemApi = {
  listDictionaries: (signal?: AbortSignal) =>
    apiRequest<DictionaryTypeDto[]>('/api/v1/dictionaries', { signal }),

  createDictionary: (input: CreateDictionaryTypeInput) =>
    apiRequest<DictionaryTypeDto>('/api/v1/dictionaries', {
      method: 'POST',
      body: input,
      suppressValidationError: true,
    }),

  createDictionaryItem: (typeCode: string, input: UpsertDictionaryItemInput) =>
    apiRequest<DictionaryItemDto>(
      `/api/v1/dictionaries/${encodeURIComponent(typeCode)}/items`,
      {
        method: 'POST',
        body: input,
        suppressValidationError: true,
      },
    ),

  updateDictionaryItem: (typeCode: string, itemId: string, input: UpdateDictionaryItemInput) =>
    apiRequest<DictionaryItemDto>(
      `/api/v1/dictionaries/${encodeURIComponent(typeCode)}/items/${encodeURIComponent(itemId)}`,
      {
        method: 'PATCH',
        body: input,
        suppressValidationError: true,
      },
    ),

  getSettings: (signal?: AbortSignal) =>
    apiRequest<SystemSettingDto[]>('/api/v1/settings', { signal }),

  getDefaults: (signal?: AbortSignal) =>
    apiRequest<SiteDefaultsDto>('/api/v1/settings/defaults', { signal }),

  updateSettings: (input: UpdateSystemSettingsInput) =>
    apiRequest<SystemSettingDto[]>('/api/v1/settings', {
      method: 'PATCH',
      body: input,
      suppressValidationError: true,
    }),
};
