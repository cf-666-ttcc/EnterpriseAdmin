import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { App as AntdApp } from 'antd';
import { MemoryRouter } from 'react-router-dom';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { CacheManagementPage } from '@/features/cache/pages/CacheManagementPage';
import type { CacheOverviewDto, CacheRegionPreviewDto } from '@/features/cache/types';
import { I18nProvider } from '@/shared/i18n';

const mockGetOverview = vi.fn();
const mockPreviewRegion = vi.fn();
const mockEvictRegion = vi.fn();
const mockEvictTarget = vi.fn();
const mockWarmupRegion = vi.fn();
const mockEvictAll = vi.fn();
const mockWarmupAll = vi.fn();
const mockRefreshUser = vi.fn();

let grantedPermissions = new Set(['cache.read', 'cache.manage']);
let grantedButtons = new Set(['btn.cache.manage']);

vi.mock('@/features/cache/api', () => ({
  cacheApi: {
    getOverview: (...args: unknown[]) => mockGetOverview(...args),
    previewRegion: (...args: unknown[]) => mockPreviewRegion(...args),
    evictRegion: (...args: unknown[]) => mockEvictRegion(...args),
    evictTarget: (...args: unknown[]) => mockEvictTarget(...args),
    warmupRegion: (...args: unknown[]) => mockWarmupRegion(...args),
    evictAll: (...args: unknown[]) => mockEvictAll(...args),
    warmupAll: (...args: unknown[]) => mockWarmupAll(...args),
  },
}));

vi.mock('@/app/providers/AuthContext', () => ({
  useAuth: () => ({
    hasPermission: (code: string) => grantedPermissions.has(code),
    hasButton: (code: string) => grantedButtons.has(code),
    refreshUser: () => mockRefreshUser(),
  }),
  useAuthAccess: () => ({
    hasPermission: (code: string) => grantedPermissions.has(code),
    hasButton: (code: string) => grantedButtons.has(code),
  }),
}));

vi.mock('@/app/providers/UserPreferencesContext', () => ({
  useDisplayFormat: () => ({
    formatDateTime: (v: string) => v,
  }),
  useUserPreferences: () => ({
    getTablePreference: () => undefined,
    saveTablePreference: vi.fn(),
  }),
}));

const sampleOverview: CacheOverviewDto = {
  generatedAtUtc: '2026-12-18T10:00:00Z',
  backend: {
    provider: 'InMemory',
    isDistributed: false,
    memorySizeLimitMb: 128,
    defaultExpirationMinutes: 5,
    currentEntryCount: 12,
    currentEstimatedSizeBytes: 2048,
    totalHits: 80,
    totalMisses: 20,
    hitRatioPercent: 80,
    authGeneration: 4,
    authTrackedTagCount: 3,
  },
  regions: [
    {
      key: 'auth.users',
      displayName: '用户档案与会话状态',
      moduleKey: 'permissions',
      tag: 'auth:user:*',
      description: '用户缓存',
      autoInvalidationNote: '修改用户后失效',
      expirationMinutes: 5,
      supportsTargetEviction: true,
      targetKind: 'user',
      targetHint: '输入用户 GUID',
      supportsWarmup: false,
      supportsPreview: false,
      evictionWarning: '会刷新代际号',
      hits: 50,
      misses: 10,
      hitRatioPercent: 83.33,
      autoEvictions: 2,
      manualEvictions: 1,
      warmups: 0,
      lastManualEvictedAtUtc: '2026-12-18T09:50:00Z',
      lastManualEvictedBy: 'sysadmin',
    },
    {
      key: 'system.dictionaries',
      displayName: '数据字典',
      moduleKey: 'system',
      tag: 'system:dictionaries',
      description: '数据字典缓存',
      autoInvalidationNote: '编辑字典后失效',
      expirationMinutes: 10,
      supportsTargetEviction: true,
      targetKind: 'dictionaryCode',
      targetHint: '输入字典编码',
      supportsWarmup: true,
      supportsPreview: true,
      evictionWarning: null,
      hits: 30,
      misses: 10,
      hitRatioPercent: 75,
      autoEvictions: 1,
      manualEvictions: 0,
      warmups: 1,
      lastManualEvictedAtUtc: null,
      lastManualEvictedBy: null,
    },
  ],
};

const samplePreview: CacheRegionPreviewDto = {
  regionKey: 'system.dictionaries',
  generatedAtUtc: '2026-12-18T10:00:00Z',
  itemCount: 1,
  summary: '共 1 组字典',
  items: [
    {
      key: 'expense_category',
      label: '报销类别',
      detail: '4 项',
      status: 'Active',
    },
  ],
};

const renderPage = () => {
  const qc = new QueryClient({
    defaultOptions: { queries: { retry: false } },
  });
  return render(
    <QueryClientProvider client={qc}>
      <I18nProvider locale="zh-CN">
        <AntdApp>
          <MemoryRouter>
            <CacheManagementPage />
          </MemoryRouter>
        </AntdApp>
      </I18nProvider>
    </QueryClientProvider>,
  );
};

describe('CacheManagementPage', () => {
  beforeEach(() => {
    vi.clearAllMocks();
    grantedPermissions = new Set(['cache.read', 'cache.manage']);
    grantedButtons = new Set(['btn.cache.manage']);
    mockGetOverview.mockResolvedValue(sampleOverview);
    mockPreviewRegion.mockResolvedValue(samplePreview);
    mockWarmupAll.mockResolvedValue({
      operation: 'warmup_all',
      affectedRegions: ['system.dictionaries'],
      targetId: null,
      executedAtUtc: '2026-12-18T10:01:00Z',
      message: 'ok',
    });
    mockEvictTarget.mockResolvedValue({
      operation: 'evict_target',
      affectedRegions: ['system.dictionaries'],
      targetId: 'expense_category',
      executedAtUtc: '2026-12-18T10:02:00Z',
      message: 'ok',
    });
    mockRefreshUser.mockResolvedValue(null);
  });

  it('renders backend stats, previews public region, triggers warmup-all, and submits target eviction', async () => {
    const user = userEvent.setup({ delay: null });
    renderPage();

    await waitFor(() => {
      expect(screen.getByText('InMemory')).toBeInTheDocument();
      expect(screen.getByText('auth.users')).toBeInTheDocument();
      expect(screen.getByText('system.dictionaries')).toBeInTheDocument();
    });

    // Preview public region
    await user.click(screen.getByTestId('cache-preview-system.dictionaries'));
    await waitFor(() => {
      expect(mockPreviewRegion).toHaveBeenCalledWith('system.dictionaries', expect.anything());
      expect(screen.getByText('共 1 组字典')).toBeInTheDocument();
      expect(screen.getByText('expense_category')).toBeInTheDocument();
    });

    // Warmup all public regions
    await user.click(screen.getByTestId('cache-warmup-all-btn'));
    await waitFor(() => {
      expect(mockWarmupAll).toHaveBeenCalled();
    });

    // Target eviction on system.dictionaries (without dictionaries.manage perm -> plain Input)
    await user.click(screen.getByTestId('cache-evict-target-system.dictionaries'));
    await user.type(screen.getByTestId('cache-target-input'), 'expense_category');
    await user.click(screen.getByTestId('cache-target-confirm-btn'));
    await waitFor(() => {
      expect(mockEvictTarget).toHaveBeenCalledWith('system.dictionaries', {
        targetId: 'expense_category',
      });
    });
  });

  it('hides management actions when user only has cache.read', async () => {
    grantedPermissions = new Set(['cache.read']);
    grantedButtons = new Set();
    renderPage();

    await waitFor(() => {
      expect(screen.getByText('system.dictionaries')).toBeInTheDocument();
    });

    expect(screen.queryByTestId('cache-warmup-all-btn')).not.toBeInTheDocument();
    expect(screen.queryByTestId('cache-evict-all-btn')).not.toBeInTheDocument();
    expect(screen.queryByTestId('cache-evict-system.dictionaries')).not.toBeInTheDocument();
    expect(screen.getByTestId('cache-preview-system.dictionaries')).toBeInTheDocument();
  });
});
