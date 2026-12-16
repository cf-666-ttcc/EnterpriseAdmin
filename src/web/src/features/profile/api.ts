import { apiRequest } from '@/api/client';
import type {
  PatchPreferenceGroupInput,
  PreferenceGroupDto,
  PreferenceGroupKey,
  StoredFileDto,
  UpdateAvatarInput,
  UserPreferencesDto,
  UserProfileDto,
} from './types';

export const profileApi = {
  getProfile: (signal?: AbortSignal) =>
    apiRequest<UserProfileDto>('/api/v1/me/profile', { signal }),

  uploadAvatarFile: (file: File) => {
    const formData = new FormData();
    formData.append('file', file);
    return apiRequest<StoredFileDto>('/api/v1/files?purpose=avatar', {
      method: 'POST',
      body: formData,
      suppressValidationError: true,
    });
  },

  updateAvatar: (input: UpdateAvatarInput) =>
    apiRequest<UserProfileDto>('/api/v1/me/avatar', {
      method: 'PUT',
      body: input,
      suppressValidationError: true,
    }),

  deleteAvatar: (rowVersion: string) =>
    apiRequest<UserProfileDto>(`/api/v1/me/avatar?rowVersion=${encodeURIComponent(rowVersion)}`, {
      method: 'DELETE',
      suppressValidationError: true,
    }),

  getPreferences: (
    signal?: AbortSignal,
    options?: { suppressUnauthorizedHandler?: boolean; suppressGlobalError?: boolean },
  ) =>
    apiRequest<UserPreferencesDto>('/api/v1/me/preferences', {
      signal,
      suppressUnauthorizedHandler: options?.suppressUnauthorizedHandler,
      suppressGlobalError: options?.suppressGlobalError,
    }),

  patchPreferences: (
    group: PreferenceGroupKey,
    input: PatchPreferenceGroupInput,
    options?: { suppressUnauthorizedHandler?: boolean; suppressGlobalError?: boolean },
  ) =>
    apiRequest<PreferenceGroupDto>(`/api/v1/me/preferences/${encodeURIComponent(group)}`, {
      method: 'PATCH',
      body: input,
      suppressValidationError: true,
      suppressUnauthorizedHandler: options?.suppressUnauthorizedHandler,
      suppressGlobalError: options?.suppressGlobalError,
    }),
};
