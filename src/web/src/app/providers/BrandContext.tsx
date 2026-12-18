import { createContext, useContext } from 'react';
import type { PublicBrandDto } from '@/api/types';

export const brandKeys = {
  public: ['public-brand'] as const,
};

export interface SiteBrandState {
  siteName: string;
  primaryColor: string;
  logoUrl: string;
  hasCustomLogo: boolean;
  defaultLocale: string;
  defaultTimezone: string;
  defaultDateFormat: string;
  isLoaded: boolean;
  isError: boolean;
  refreshBrand: () => Promise<void>;
}

export const DEFAULT_BRAND: PublicBrandDto = {
  siteName: '企业后台管理',
  primaryColor: '#1890ff',
  logoUrl: null,
  hasCustomLogo: false,
  defaultLocale: 'zh-CN',
  defaultTimezone: 'Asia/Shanghai',
  defaultDateFormat: 'YYYY-MM-DD',
};

export const BrandContext = createContext<SiteBrandState>({
  siteName: DEFAULT_BRAND.siteName,
  primaryColor: DEFAULT_BRAND.primaryColor,
  logoUrl: '/brand.svg',
  hasCustomLogo: false,
  defaultLocale: DEFAULT_BRAND.defaultLocale,
  defaultTimezone: DEFAULT_BRAND.defaultTimezone,
  defaultDateFormat: DEFAULT_BRAND.defaultDateFormat,
  isLoaded: false,
  isError: false,
  refreshBrand: async () => {},
});

export function useSiteBrand(): SiteBrandState {
  return useContext(BrandContext);
}
