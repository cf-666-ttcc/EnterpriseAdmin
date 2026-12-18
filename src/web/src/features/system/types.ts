import type { components } from '@openapi-schema';

type Schemas = components['schemas'];

export type DictionaryItemDto = Schemas['DictionaryItemDto'];
export type DictionaryTypeDto = Schemas['DictionaryTypeDto'];

export interface CreateDictionaryTypeInput {
  code: string;
  name: string;
  description?: string;
}

export type UpsertDictionaryItemInput = Schemas['CreateDictionaryItemRequest'];

export type UpdateDictionaryItemInput = Partial<Omit<UpsertDictionaryItemInput, 'value'>> & {
  rowVersion: string;
};

export type SystemSettingDto = Schemas['SystemSettingDto'];

export interface UpdateSystemSettingsInput {
  settings: Record<string, string>;
  rowVersions: Record<string, string | null>;
}

export type SiteDefaultsDto = Schemas['SiteDefaultsDto'];

export type SettingGroupKey =
  | 'brand'
  | 'regional'
  | 'files'
  | 'messaging'
  | 'monitoring'
  | 'maintenance'
  | 'security'
  | 'retention'
  | (string & {});
export type GroupedSettingItemDto = Schemas['GroupedSettingItemDto'];
export type SettingValueSource = GroupedSettingItemDto['source'];

export type SettingGroupDto = Omit<Schemas['SettingGroupDto'], 'group' | 'items'> & {
  group: SettingGroupKey;
  items: GroupedSettingItemDto[];
};

export interface PatchSettingGroupInput {
  expectedVersion: number;
  reason: string;
  values: Record<string, string | null>;
}

export type SettingDiffEntry = Schemas['SettingDiffEntry'];

export type SettingRevisionDto = Omit<Schemas['SettingRevisionDto'], 'group' | 'values' | 'diff'> & {
  group: SettingGroupKey;
  values: Record<string, string | null>;
  diff?: SettingDiffEntry[] | Record<string, { oldValue?: string | null; newValue?: string | null }> | null;
};

export type RestoreSettingRevisionInput = Schemas['RestoreSettingRevisionRequest'];
export type PublicBrandDto = Schemas['PublicBrandDto'];
export type DictionaryReferenceSummaryDto = Schemas['DictionaryReferenceSummary'];
export type DictionaryItemReferencesDto = Schemas['DictionaryItemReferencesDto'];

export type UserSessionDto = Schemas['UserSessionDto'];
export type SessionSummaryDto = Schemas['SessionSummaryDto'];
export type RevokeSessionsResultDto = Schemas['RevokeSessionsResultDto'];
export type ClientIpInfoDto = Schemas['ClientIpInfoDto'];
export type RetentionTablePreviewDto = Schemas['RetentionTablePreviewDto'];
export type RetentionPreviewDto = Schemas['RetentionPreviewDto'];

export interface SessionListParams {
  page?: number;
  pageSize?: number;
  keyword?: string;
  departmentId?: string;
  userId?: string;
  clientIp?: string;
  includeRevoked?: boolean;
}
