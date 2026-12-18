import React, { createContext, useCallback, useContext, useEffect, useMemo } from 'react';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { openapiClient, unwrapOpenApi } from '@/api/openapiClient';
import type { PublicBrandDto } from '@/api/types';

// eslint-disable-next-line react-refresh/only-export-components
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

const DEFAULT_BRAND: PublicBrandDto = {
  siteName: '企业后台管理',
  primaryColor: '#1890ff',
  logoUrl: null,
  hasCustomLogo: false,
  defaultLocale: 'zh-CN',
  defaultTimezone: 'Asia/Shanghai',
  defaultDateFormat: 'YYYY-MM-DD',
};

const HEX_COLOR_RE = /^#[0-9a-fA-F]{6}$/;

const BrandContext = createContext<SiteBrandState>({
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

export const BrandProvider: React.FC<{ children: React.ReactNode }> = ({ children }) => {
  const qc = useQueryClient();

  const query = useQuery<PublicBrandDto>({
    queryKey: brandKeys.public,
    queryFn: ({ signal }) =>
      unwrapOpenApi<PublicBrandDto>(
        openapiClient.GET('/api/v1/settings/public', { signal }),
        'GET',
        {
          suppressUnauthorizedHandler: true,
          suppressGlobalError: true,
        },
      ),
    staleTime: 5 * 60_000,
    retry: false,
  });

  const resolved = useMemo<Omit<SiteBrandState, 'refreshBrand'>>(() => {
    const data = query.data;
    const siteName = data?.siteName?.trim() || DEFAULT_BRAND.siteName;
    const primaryColor =
      data?.primaryColor && HEX_COLOR_RE.test(data.primaryColor)
        ? data.primaryColor
        : DEFAULT_BRAND.primaryColor;
    const customLogo = data?.logoUrl?.trim() || null;
    return {
      siteName,
      primaryColor,
      logoUrl: customLogo || '/brand.svg',
      hasCustomLogo: data?.hasCustomLogo ?? Boolean(customLogo),
      defaultLocale: data?.defaultLocale || DEFAULT_BRAND.defaultLocale,
      defaultTimezone: data?.defaultTimezone || DEFAULT_BRAND.defaultTimezone,
      defaultDateFormat: data?.defaultDateFormat || DEFAULT_BRAND.defaultDateFormat,
      isLoaded: query.isSuccess,
      isError: query.isError,
    };
  }, [query.data, query.isError, query.isSuccess]);

  useEffect(() => {
    const iconLink = document.querySelector<HTMLLinkElement>('link[rel="icon"]');
    if (iconLink && iconLink.getAttribute('href') !== resolved.logoUrl) {
      iconLink.setAttribute('href', resolved.logoUrl);
    }
  }, [resolved.logoUrl]);

  const refreshBrand = useCallback(async () => {
    await qc.invalidateQueries({ queryKey: brandKeys.public });
  }, [qc]);

  const value = useMemo<SiteBrandState>(
    () => ({ ...resolved, refreshBrand }),
    [refreshBrand, resolved],
  );

  return <BrandContext.Provider value={value}>{children}</BrandContext.Provider>;
};

// eslint-disable-next-line react-refresh/only-export-components
export function useSiteBrand(): SiteBrandState {
  return useContext(BrandContext);
}
