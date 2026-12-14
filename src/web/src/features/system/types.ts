export interface DictionaryItemDto {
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

export interface SystemSettingDto {
  key: string;
  value: string;
  valueType: string;
  description?: string | null;
  updatedAtUtc?: string | null;
}

export interface UpdateSystemSettingsInput {
  settings: Record<string, string>;
}
