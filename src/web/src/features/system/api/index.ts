import {
  createFileUploadBodySerializer,
  openapiClient,
  unwrapOpenApi,
} from '@/api/openapiClient';
import type { PagedResult } from '@/api/types';
import type { StoredFileDto } from '@/features/profile/types';
import type {
  ClientIpInfoDto,
  CreateDictionaryTypeInput,
  DictionaryItemDto,
  DictionaryItemReferencesDto,
  DictionaryTypeDto,
  PatchSettingGroupInput,
  PublicBrandDto,
  RestoreSettingRevisionInput,
  RetentionPreviewDto,
  RevokeSessionsResultDto,
  SessionListParams,
  SessionSummaryDto,
  SettingGroupDto,
  SettingRevisionDto,
  SiteDefaultsDto,
  SystemSettingDto,
  UpdateDictionaryItemInput,
  UpdateSystemSettingsInput,
  UpsertDictionaryItemInput,
  UserSessionDto,
} from '../types';

export const systemApi = {
  listDictionaries: (signal?: AbortSignal) =>
    unwrapOpenApi<DictionaryTypeDto[]>(
      openapiClient.GET('/api/v1/dictionaries', { signal }),
      'GET',
    ),

  createDictionary: (input: CreateDictionaryTypeInput) =>
    unwrapOpenApi<DictionaryTypeDto>(
      openapiClient.POST('/api/v1/dictionaries', {
        body: {
          code: input.code,
          name: input.name,
          description: input.description ?? null,
        },
      }),
      'POST',
    ),

  createDictionaryItem: (typeCode: string, input: UpsertDictionaryItemInput) =>
    unwrapOpenApi<DictionaryItemDto>(
      openapiClient.POST('/api/v1/dictionaries/{code}/items', {
        params: { path: { code: typeCode } },
        body: {
          value: input.value,
          label: input.label,
          sortOrder: input.sortOrder ?? 0,
          isActive: input.isActive ?? true,
        },
      }),
      'POST',
    ),

  updateDictionaryItem: (typeCode: string, itemId: string, input: UpdateDictionaryItemInput) =>
    unwrapOpenApi<DictionaryItemDto>(
      openapiClient.PATCH('/api/v1/dictionaries/{code}/items/{itemId}', {
        params: { path: { code: typeCode, itemId } },
        body: {
          label: input.label ?? null,
          sortOrder: input.sortOrder ?? null,
          isActive: input.isActive ?? null,
          rowVersion: input.rowVersion,
        },
      }),
      'PATCH',
    ),

  getDictionaryItemReferences: (typeCode: string, itemId: string, signal?: AbortSignal) =>
    unwrapOpenApi<DictionaryItemReferencesDto>(
      openapiClient.GET('/api/v1/dictionaries/{code}/items/{itemId}/references', {
        params: { path: { code: typeCode, itemId } },
        signal,
      }),
      'GET',
      { suppressGlobalError: true },
    ),

  getSettings: (signal?: AbortSignal) =>
    unwrapOpenApi<SystemSettingDto[]>(
      openapiClient.GET('/api/v1/settings', { signal }),
      'GET',
    ),

  getDefaults: (signal?: AbortSignal) =>
    unwrapOpenApi<SiteDefaultsDto>(
      openapiClient.GET('/api/v1/settings/defaults', { signal }),
      'GET',
    ),

  getPublicBrand: (signal?: AbortSignal) =>
    unwrapOpenApi<PublicBrandDto>(
      openapiClient.GET('/api/v1/settings/public', { signal }),
      'GET',
      { suppressGlobalError: true },
    ),

  brandLogoUrl: (version?: string | number | null) =>
    version ? `/api/v1/settings/brand-logo?v=${encodeURIComponent(String(version))}` : '/api/v1/settings/brand-logo',

  uploadBrandLogo: (file: File) =>
    unwrapOpenApi<StoredFileDto>(
      openapiClient.POST('/api/v1/files', {
        params: { query: { purpose: 'brand-logo' } },
        body: { file: file as unknown as string },
        bodySerializer: createFileUploadBodySerializer(file),
      }),
      'POST',
    ),

  getSettingGroups: (signal?: AbortSignal) =>
    unwrapOpenApi<SettingGroupDto[]>(
      openapiClient.GET('/api/v1/settings/groups', { signal }),
      'GET',
    ),

  getClientIp: (signal?: AbortSignal) =>
    unwrapOpenApi<ClientIpInfoDto>(
      openapiClient.GET('/api/v1/settings/client-ip', { signal }),
      'GET',
    ),

  previewRetention: () =>
    unwrapOpenApi<RetentionPreviewDto>(
      openapiClient.POST('/api/v1/system/retention/preview', {}),
      'POST',
    ),

  patchSettingGroup: (group: string, input: PatchSettingGroupInput) =>
    unwrapOpenApi<SettingGroupDto>(
      openapiClient.PATCH('/api/v1/settings/groups/{group}', {
        params: { path: { group } },
        body: {
          expectedVersion: input.expectedVersion,
          reason: input.reason,
          values: input.values as Record<string, string>,
        },
      }),
      'PATCH',
    ),

  getSettingHistory: (params: { group?: string; page?: number; pageSize?: number }, signal?: AbortSignal) =>
    unwrapOpenApi<PagedResult<SettingRevisionDto>>(
      openapiClient.GET('/api/v1/settings/history', {
        params: {
          query: {
            group: params.group || undefined,
            page: params.page ?? 1,
            pageSize: params.pageSize ?? 20,
          },
        },
        signal,
      }),
      'GET',
    ),

  restoreSettingRevision: (revisionId: string, input: RestoreSettingRevisionInput) =>
    unwrapOpenApi<SettingGroupDto>(
      openapiClient.POST('/api/v1/settings/revisions/{id}/restore', {
        params: { path: { id: revisionId } },
        body: input,
      }),
      'POST',
    ),

  updateSettings: (input: UpdateSystemSettingsInput) =>
    unwrapOpenApi<SystemSettingDto[]>(
      openapiClient.PATCH('/api/v1/settings', {
        body: {
          settings: input.settings,
          rowVersions: input.rowVersions as Record<string, string>,
        },
      }),
      'PATCH',
    ),

  listSessions: (params: SessionListParams, signal?: AbortSignal) =>
    unwrapOpenApi<PagedResult<UserSessionDto>>(
      openapiClient.GET('/api/v1/sessions', {
        params: {
          query: {
            page: params.page ?? 1,
            pageSize: params.pageSize ?? 20,
            keyword: params.keyword,
            departmentId: params.departmentId,
            userId: params.userId,
            clientIp: params.clientIp,
            includeRevoked: params.includeRevoked ?? false,
          },
        },
        signal,
      }),
      'GET',
    ),

  getSessionsSummary: (signal?: AbortSignal) =>
    unwrapOpenApi<SessionSummaryDto>(
      openapiClient.GET('/api/v1/sessions/summary', { signal }),
      'GET',
    ),

  revokeSession: (id: string) =>
    unwrapOpenApi<void>(
      openapiClient.POST('/api/v1/sessions/{id}/revoke', {
        params: { path: { id } },
      }),
      'POST',
    ),

  revokeUserSessions: (userId: string) =>
    unwrapOpenApi<RevokeSessionsResultDto>(
      openapiClient.POST('/api/v1/users/{userId}/sessions/revoke-all', {
        params: { path: { userId } },
      }),
      'POST',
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
};
