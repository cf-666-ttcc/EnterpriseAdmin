import type { components } from '@openapi-schema';
import type { SiteDefaultsDto } from '@/api/types';

export type { StoredFileDto } from '@/api/types';

type Schemas = components['schemas'];

export type PreferenceGroupKey = 'appearance' | 'locale' | 'home' | 'notifications' | 'tables';

export interface TablePreference {
  density?: 'large' | 'middle' | 'small';
  hiddenColumns?: string[];
  columnOrder?: string[];
  columnWidths?: Record<string, number>;
}

export type UserProfileDto = Schemas['UserProfileDto'];
export type UpdateAvatarInput = Schemas['UpdateAvatarRequest'];
export type PersonalAuthHistoryItemDto = Schemas['PersonalAuthHistoryItemDto'];

// OpenAPI maps free-form JSON dictionary values to Record<string, never>; narrow back to unknown
export type PreferenceGroupDto = Omit<Schemas['PreferenceGroupDto'], 'overrides' | 'effective'> & {
  overrides: Record<string, unknown>;
  effective: Record<string, unknown>;
};

export type UserPreferencesDto = Omit<
  Schemas['UserPreferencesDto'],
  'siteDefaults' | 'appearance' | 'locale' | 'home' | 'notifications' | 'tables'
> & {
  siteDefaults: SiteDefaultsDto;
  appearance: PreferenceGroupDto;
  locale: PreferenceGroupDto;
  home: PreferenceGroupDto;
  notifications: PreferenceGroupDto;
  tables: PreferenceGroupDto;
};

export type PatchPreferenceGroupInput = Omit<Schemas['PatchPreferenceGroupRequest'], 'resetToDefault' | 'values'> & {
  resetToDefault?: boolean;
  values?: Record<string, unknown> | null;
};
