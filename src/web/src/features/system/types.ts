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
