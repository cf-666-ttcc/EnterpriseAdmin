import { apiRequest } from '@/api/client';
import type { PagedResult } from '@/api/types';
import type { StoredFileDto } from '@/features/profile/types';
import type {
  CreateDictionaryTypeInput,
  DictionaryItemDto,
  DictionaryItemReferencesDto,
  DictionaryTypeDto,
  PatchSettingGroupInput,
  PublicBrandDto,
  RestoreSettingRevisionInput,
  SettingGroupDto,
  SettingRevisionDto,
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

  getDictionaryItemReferences: (typeCode: string, itemId: string, signal?: AbortSignal) =>
    apiRequest<DictionaryItemReferencesDto>(
      `/api/v1/dictionaries/${encodeURIComponent(typeCode)}/items/${encodeURIComponent(itemId)}/references`,
      { signal, suppressGlobalError: true },
    ),

  getSettings: (signal?: AbortSignal) =>
    apiRequest<SystemSettingDto[]>('/api/v1/settings', { signal }),

  getDefaults: (signal?: AbortSignal) =>
    apiRequest<SiteDefaultsDto>('/api/v1/settings/defaults', { signal }),

  getPublicBrand: (signal?: AbortSignal) =>
    apiRequest<PublicBrandDto>('/api/v1/settings/public', { signal, suppressGlobalError: true }),

  brandLogoUrl: (version?: string | number | null) =>
    version ? `/api/v1/settings/brand-logo?v=${encodeURIComponent(String(version))}` : '/api/v1/settings/brand-logo',

  uploadBrandLogo: (file: File) => {
    const formData = new FormData();
    formData.append('file', file);
    return apiRequest<StoredFileDto>('/api/v1/files', {
      method: 'POST',
      query: { purpose: 'brand-logo' },
      body: formData,
      suppressGlobalError: true,
    });
  },

  getSettingGroups: (signal?: AbortSignal) =>
    apiRequest<SettingGroupDto[]>('/api/v1/settings/groups', { signal }),

  patchSettingGroup: (group: string, input: PatchSettingGroupInput) =>
    apiRequest<SettingGroupDto>(`/api/v1/settings/groups/${encodeURIComponent(group)}`, {
      method: 'PATCH',
      body: input,
      suppressValidationError: true,
    }),

  getSettingHistory: (params: { group?: string; page?: number; pageSize?: number }, signal?: AbortSignal) =>
    apiRequest<PagedResult<SettingRevisionDto>>('/api/v1/settings/history', {
      query: {
        group: params.group || undefined,
        page: params.page ?? 1,
        pageSize: params.pageSize ?? 20,
      },
      signal,
    }),

  restoreSettingRevision: (revisionId: string, input: RestoreSettingRevisionInput) =>
    apiRequest<SettingGroupDto>(
      `/api/v1/settings/revisions/${encodeURIComponent(revisionId)}/restore`,
      {
        method: 'POST',
        body: input,
        suppressValidationError: true,
      },
    ),

  updateSettings: (input: UpdateSystemSettingsInput) =>
    apiRequest<SystemSettingDto[]>('/api/v1/settings', {
      method: 'PATCH',
      body: input,
      suppressValidationError: true,
    }),
};
