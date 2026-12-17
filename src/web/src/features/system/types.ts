export interface DictionaryItemDto {
  rowVersion: string;
  id: string;
  value: string;
  label: string;
  sortOrder: number;
  isActive: boolean;
}

export interface DictionaryTypeDto {
  id: string;
  code: string;
  name: string;
  description?: string | null;
  isActive: boolean;
  items: DictionaryItemDto[];
}

export interface CreateDictionaryTypeInput {
  code: string;
  name: string;
  description?: string;
}

export interface UpsertDictionaryItemInput {
  value: string;
  label: string;
  sortOrder: number;
  isActive: boolean;
}

export type UpdateDictionaryItemInput = Partial<Omit<UpsertDictionaryItemInput, 'value'>> & {
  rowVersion: string;
};

export interface SystemSettingDto {
  rowVersion: string | null;
  key: string;
  value: string;
  valueType: string;
  description?: string | null;
  updatedAtUtc?: string | null;
}

export interface UpdateSystemSettingsInput {
  settings: Record<string, string>;
  rowVersions: Record<string, string | null>;
}

export interface SiteDefaultsDto {
  siteName: string;
  defaultLocale: string;
  defaultTimezone: string;
  defaultDateFormat: string;
}

export type SettingGroupKey = 'brand' | 'regional' | 'files' | 'messaging' | (string & {});
export type SettingValueSource = 'Saved' | 'Default';

export interface GroupedSettingItemDto {
  key: string;
  displayName: string;
  value: string;
  defaultValue: string;
  source: SettingValueSource;
  valueType: string;
  description?: string | null;
  allowedRange?: string | null;
  effectiveTiming?: string | null;
  isPublic?: boolean;
  updatedAtUtc?: string | null;
}

export interface SettingGroupDto {
  group: SettingGroupKey;
  displayName?: string | null;
  versionNumber: number;
  rowVersion?: string | null;
  items: GroupedSettingItemDto[];
}

export interface PatchSettingGroupInput {
  expectedVersion: number;
  reason: string;
  values: Record<string, string | null>;
}

export interface SettingDiffEntry {
  key: string;
  oldValue?: string | null;
  newValue?: string | null;
}

export interface SettingRevisionDto {
  id: string;
  group: SettingGroupKey;
  versionNumber: number;
  values: Record<string, string | null>;
  diff?: SettingDiffEntry[] | Record<string, { oldValue?: string | null; newValue?: string | null }> | null;
  reason: string;
  restoredFromRevisionId?: string | null;
  actorId: string;
  actorName: string;
  traceId?: string | null;
  createdAtUtc: string;
}

export interface RestoreSettingRevisionInput {
  expectedVersion: number;
  reason: string;
}

export interface PublicBrandDto {
  siteName: string;
  primaryColor: string;
  logoUrl?: string | null;
  hasCustomLogo?: boolean;
  defaultLocale: string;
  defaultTimezone: string;
  defaultDateFormat: string;
}

export interface DictionaryReferenceSummaryDto {
  resourceType: string;
  displayName: string;
  count: number;
}

export interface DictionaryItemReferencesDto {
  dictionaryCode: string;
  itemValue: string;
  referenceCount: number;
  summary?: string | null;
  details?: DictionaryReferenceSummaryDto[];
}
