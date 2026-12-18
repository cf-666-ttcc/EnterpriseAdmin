import React, { useCallback, useEffect, useMemo } from 'react';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { openapiClient, unwrapOpenApi } from '@/api/openapiClient';
import type { PublicBrandDto } from '@/api/types';
import { setupApi, setupKeys } from '@/features/setup/api';
import type { SetupStatusDto } from '@/features/setup/types';
import {
  BrandContext,
  DEFAULT_BRAND,
  brandKeys,
  type SiteBannerLevel,
  type SiteBrandState,
} from './BrandContext';

const HEX_COLOR_RE = /^#[0-9a-fA-F]{6}$/;

function normalizeBannerLevel(raw?: string | null): SiteBannerLevel {
  if (raw === 'warning' || raw === 'error') return raw;
  return 'info';
}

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

  const setupQuery = useQuery<SetupStatusDto>({
    queryKey: setupKeys.status,
    queryFn: ({ signal }) => setupApi.getStatus(signal),
    staleTime: 60_000,
    retry: false,
  });

  const resolved = useMemo<Omit<SiteBrandState, 'refreshBrand' | 'refreshSetupStatus'>>(() => {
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
      maintenanceModeEnabled: Boolean(data?.maintenanceModeEnabled),
      maintenanceMessage: data?.maintenanceMessage?.trim() || DEFAULT_BRAND.maintenanceMessage || '',
      siteBannerEnabled: Boolean(data?.siteBannerEnabled),
      siteBannerMessage: data?.siteBannerMessage?.trim() || '',
      siteBannerLevel: normalizeBannerLevel(data?.siteBannerLevel),
      setupStatus: setupQuery.data ?? null,
      setupStatusLoaded: setupQuery.isFetched,
      isLoaded: query.isSuccess,
      isError: query.isError,
    };
  }, [query.data, query.isError, query.isSuccess, setupQuery.data, setupQuery.isFetched]);

  useEffect(() => {
    const iconLink = document.querySelector<HTMLLinkElement>('link[rel="icon"]');
    if (iconLink && iconLink.getAttribute('href') !== resolved.logoUrl) {
      iconLink.setAttribute('href', resolved.logoUrl);
    }
  }, [resolved.logoUrl]);

  const refreshBrand = useCallback(async () => {
    await qc.invalidateQueries({ queryKey: brandKeys.public });
  }, [qc]);

  const refreshSetupStatus = useCallback(async () => {
    await qc.invalidateQueries({ queryKey: setupKeys.status });
  }, [qc]);

  const value = useMemo<SiteBrandState>(
    () => ({ ...resolved, refreshBrand, refreshSetupStatus }),
    [refreshBrand, refreshSetupStatus, resolved],
  );

  return <BrandContext.Provider value={value}>{children}</BrandContext.Provider>;
};
