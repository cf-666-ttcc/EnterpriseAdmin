import { createContext, useContext } from 'react';
import type { PublicBrandDto } from '@/api/types';
import type { SetupStatusDto } from '@/features/setup/types';

export const brandKeys = {
  public: ['public-brand'] as const,
};

export type SiteBannerLevel = 'info' | 'warning' | 'error';

export interface SiteBrandState {
  siteName: string;
  primaryColor: string;
  logoUrl: string;
  hasCustomLogo: boolean;
  defaultLocale: string;
  defaultTimezone: string;
  defaultDateFormat: string;
  maintenanceModeEnabled: boolean;
  maintenanceMessage: string;
  siteBannerEnabled: boolean;
  siteBannerMessage: string;
  siteBannerLevel: SiteBannerLevel;
  setupStatus: SetupStatusDto | null;
  setupStatusLoaded: boolean;
  isLoaded: boolean;
  isError: boolean;
  refreshBrand: () => Promise<void>;
  refreshSetupStatus: () => Promise<void>;
}

export const DEFAULT_BRAND: PublicBrandDto = {
  siteName: '企业后台管理',
  primaryColor: '#1890ff',
  logoUrl: null,
  hasCustomLogo: false,
  defaultLocale: 'zh-CN',
  defaultTimezone: 'Asia/Shanghai',
  defaultDateFormat: 'YYYY-MM-DD',
  maintenanceModeEnabled: false,
  maintenanceMessage: '系统正在例行维护，请稍后再试。',
  siteBannerEnabled: false,
  siteBannerMessage: '',
  siteBannerLevel: 'info',
};

export const BrandContext = createContext<SiteBrandState>({
  siteName: DEFAULT_BRAND.siteName,
  primaryColor: DEFAULT_BRAND.primaryColor,
  logoUrl: '/brand.svg',
  hasCustomLogo: false,
  defaultLocale: DEFAULT_BRAND.defaultLocale,
  defaultTimezone: DEFAULT_BRAND.defaultTimezone,
  defaultDateFormat: DEFAULT_BRAND.defaultDateFormat,
  maintenanceModeEnabled: false,
  maintenanceMessage: DEFAULT_BRAND.maintenanceMessage ?? '',
  siteBannerEnabled: false,
  siteBannerMessage: '',
  siteBannerLevel: 'info',
  setupStatus: null,
  setupStatusLoaded: false,
  isLoaded: false,
  isError: false,
  refreshBrand: async () => {},
  refreshSetupStatus: async () => {},
});

export function useSiteBrand(): SiteBrandState {
  return useContext(BrandContext);
}
