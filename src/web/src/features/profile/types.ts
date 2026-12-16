import type { SiteDefaultsDto } from '@/features/system/types';

export type PreferenceGroupKey = 'appearance' | 'locale' | 'home' | 'notifications' | 'tables';

export interface TablePreference {
  density?: 'large' | 'middle' | 'small';
  hiddenColumns?: string[];
  columnOrder?: string[];
}

export interface UserProfileDto {
  id: string;
  userName: string;
  displayName: string;
  email?: string | null;
  departmentId?: string | null;
  departmentName?: string | null;
  positionName?: string | null;
  roles: string[];
  avatarFileId?: string | null;
  avatarUrl?: string | null;
  avatarRowVersion: string;
  fileStorageEnabled: boolean;
  createdAtUtc: string;
}

export interface UpdateAvatarInput {
  fileId: string;
  rowVersion: string;
}

export interface PreferenceGroupDto {
  group: string;
  schemaVersion: number;
  rowVersion?: string | null;
  overrides: Record<string, unknown>;
  effective: Record<string, unknown>;
  updatedAtUtc?: string | null;
}

export interface UserPreferencesDto {
  siteDefaults: SiteDefaultsDto;
  appearance: PreferenceGroupDto;
  locale: PreferenceGroupDto;
  home: PreferenceGroupDto;
  notifications: PreferenceGroupDto;
  tables: PreferenceGroupDto;
}

export interface PatchPreferenceGroupInput {
  rowVersion?: string | null;
  resetToDefault?: boolean;
  values?: Record<string, unknown> | null;
}

export interface StoredFileDto {
  id: string;
  originalFileName: string;
  contentType: string;
  sizeBytes: number;
  createdAtUtc: string;
  purpose: string;
}
