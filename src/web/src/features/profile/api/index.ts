import {
  createFileUploadBodySerializer,
  openapiClient,
  unwrapOpenApi,
} from '@/api/openapiClient';
import type { PagedResult, RevokeSessionsResultDto, UserSessionDto } from '@/api/types';
import type {
  PatchPreferenceGroupInput,
  PersonalAuthHistoryItemDto,
  PreferenceGroupDto,
  PreferenceGroupKey,
  StoredFileDto,
  UpdateAvatarInput,
  UserPreferencesDto,
  UserProfileDto,
} from '../types';

export const profileApi = {
  getProfile: (signal?: AbortSignal) =>
    unwrapOpenApi<UserProfileDto>(
      openapiClient.GET('/api/v1/me/profile', { signal }),
      'GET',
    ),

  uploadAvatarFile: (file: File) =>
    unwrapOpenApi<StoredFileDto>(
      openapiClient.POST('/api/v1/files', {
        params: { query: { purpose: 'avatar' } },
        body: { file: file as unknown as string },
        bodySerializer: createFileUploadBodySerializer(file),
      }),
      'POST',
    ),

  updateAvatar: (input: UpdateAvatarInput) =>
    unwrapOpenApi<UserProfileDto>(
      openapiClient.PUT('/api/v1/me/avatar', {
        body: input,
      }),
      'PUT',
    ),

  deleteAvatar: (rowVersion: string) =>
    unwrapOpenApi<UserProfileDto>(
      openapiClient.DELETE('/api/v1/me/avatar', {
        params: { query: { rowVersion } },
      }),
      'DELETE',
    ),

  getPreferences: (
    signal?: AbortSignal,
    options?: { suppressUnauthorizedHandler?: boolean; suppressGlobalError?: boolean },
  ) =>
    unwrapOpenApi<UserPreferencesDto>(
      openapiClient.GET('/api/v1/me/preferences', { signal }),
      'GET',
      {
        suppressUnauthorizedHandler: options?.suppressUnauthorizedHandler,
        suppressGlobalError: options?.suppressGlobalError,
      },
    ),

  patchPreferences: (
    group: PreferenceGroupKey,
    input: PatchPreferenceGroupInput,
    options?: { suppressUnauthorizedHandler?: boolean; suppressGlobalError?: boolean },
  ) =>
    unwrapOpenApi<PreferenceGroupDto>(
      openapiClient.PATCH('/api/v1/me/preferences/{group}', {
        params: { path: { group } },
        body: {
          rowVersion: input.rowVersion ?? null,
          values: (input.values ?? null) as Record<string, never> | null,
          resetToDefault: input.resetToDefault ?? false,
        },
      }),
      'PATCH',
      {
        suppressUnauthorizedHandler: options?.suppressUnauthorizedHandler,
        suppressGlobalError: options?.suppressGlobalError,
      },
    ),

  listMySessions: (signal?: AbortSignal) =>
    unwrapOpenApi<UserSessionDto[]>(
      openapiClient.GET('/api/v1/me/sessions', { signal }),
      'GET',
    ),

  revokeMySession: (id: string) =>
    unwrapOpenApi<void>(
      openapiClient.POST('/api/v1/me/sessions/{id}/revoke', {
        params: { path: { id } },
      }),
      'POST',
    ),

  revokeMyOtherSessions: () =>
    unwrapOpenApi<RevokeSessionsResultDto>(
      openapiClient.POST('/api/v1/me/sessions/revoke-others'),
      'POST',
    ),

  listMyAuthHistory: (params: { page?: number; pageSize?: number }, signal?: AbortSignal) =>
    unwrapOpenApi<PagedResult<PersonalAuthHistoryItemDto>>(
      openapiClient.GET('/api/v1/me/auth-history', {
        params: { query: params },
        signal,
      }),
      'GET',
    ),
};
