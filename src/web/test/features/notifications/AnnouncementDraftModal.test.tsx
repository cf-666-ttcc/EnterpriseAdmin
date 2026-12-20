import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { App as AntdApp } from 'antd';
import React from 'react';
import { MemoryRouter } from 'react-router-dom';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { AnnouncementsPage } from '@/features/notifications/pages/AnnouncementsPage';
import type { AnnouncementSummaryView, AnnouncementView } from '@/features/notifications/types';
import { I18nProvider } from '@/shared/i18n';

const mockList = vi.fn();
const mockGet = vi.fn();
const mockSave = vi.fn();
const mockGetPurposes = vi.fn();

vi.mock('@ant-design/pro-components/layout', () => ({
  PageContainer: ({
    title,
    extra,
    children,
  }: {
    title?: React.ReactNode;
    extra?: React.ReactNode;
    children?: React.ReactNode;
  }) => (
    <div>
      <div>{title}</div>
      <div>{extra}</div>
      <div>{children}</div>
    </div>
  ),
}));

vi.mock('@/app/providers/AuthContext', () => ({
  useAuth: () => ({
    hasPermission: () => true,
    hasButton: () => true,
    isModuleEnabled: () => true,
  }),
  useAuthAccess: () => ({
    hasPermission: () => true,
    hasButton: () => true,
    isModuleEnabled: () => true,
  }),
}));

vi.mock('@/app/providers/UserPreferencesContext', () => ({
  useDisplayFormat: () => ({
    displayConfig: {
      timezone: 'Asia/Shanghai',
      dateFormat: 'YYYY-MM-DD',
    },
    formatDateTime: (v?: string | null) => v ?? '-',
  }),
  useUserPreferences: () => ({
    getTablePreference: () => undefined,
    saveTablePreference: vi.fn(),
  }),
}));

vi.mock('@/features/notifications/api', () => ({
  announcementsApi: {
    list: (...args: unknown[]) => mockList(...args),
    get: (...args: unknown[]) => mockGet(...args),
    save: (...args: unknown[]) => mockSave(...args),
    preview: vi.fn(),
    publish: vi.fn(),
    withdraw: vi.fn(),
    cancelSchedule: vi.fn(),
    schedule: vi.fn(),
    receipts: vi.fn(),
  },
}));

vi.mock('@/features/files/api', () => ({
  filesApi: {
    getPurposes: (...args: unknown[]) => mockGetPurposes(...args),
    upload: vi.fn(),
  },
}));

vi.mock('@/shared/components/OrgSelectors', () => ({
  DepartmentTreeSelect: ({ value }: { value?: string[] }) => (
    <div data-testid="mock-departments" data-value={JSON.stringify(value ?? [])} />
  ),
  RoleSelect: ({ value }: { value?: string[] }) => (
    <div data-testid="mock-roles" data-value={JSON.stringify(value ?? [])} />
  ),
  UserSelect: ({ value }: { value?: string[] }) => (
    <div data-testid="mock-users" data-value={JSON.stringify(value ?? [])} />
  ),
}));

function renderAnnouncementsPage() {
  const qc = new QueryClient({
    defaultOptions: {
      queries: { retry: false },
      mutations: { retry: false },
    },
  });

  return render(
    <React.StrictMode>
      <MemoryRouter>
        <I18nProvider locale="zh-CN">
          <QueryClientProvider client={qc}>
            <AntdApp>
              <AnnouncementsPage />
            </AntdApp>
          </QueryClientProvider>
        </I18nProvider>
      </MemoryRouter>
    </React.StrictMode>,
  );
}

describe('AnnouncementsPage draft editing under React.StrictMode', () => {
  beforeEach(() => {
    mockList.mockReset();
    mockGet.mockReset();
    mockSave.mockReset();
    mockGetPurposes.mockReset();

    mockGetPurposes.mockResolvedValue({ fileStorageEnabled: true, purposes: [] });
  });

  it('hydrates draft fields and attachments after fetching announcement detail', async () => {
    const user = userEvent.setup({ delay: null });

    const summaryItem: AnnouncementSummaryView = {
      id: '01a286d1-5e66-7eeb-8c37-5462ffa3dacc',
      version: '01a286d1-5e9d-7788-9c3e-d8af41fc4065',
      title: '测试',
      summary: '测试摘要',
      requireAcknowledgement: true,
      createdAtUtc: '2026-12-18T01:00:00Z',
      publishedAtUtc: null,
      withdrawnAtUtc: null,
      canEdit: true,
      status: 'Draft',
    };

    const detailItem: AnnouncementView = {
      id: summaryItem.id,
      version: summaryItem.version,
      title: '测试',
      body: '测试正文内容',
      summary: '测试摘要',
      audience: {
        all: false,
        departments: ['01a2830d-b057-7807-aee6-b03c91c2e16f'],
        roles: ['role-1'],
        users: ['user-1'],
      },
      requireAcknowledgement: true,
      files: ['01a286d1-517e-7ae2-85ee-b6d471c8bcad'],
      publishedAtUtc: null,
      withdrawnAtUtc: null,
      status: 'Draft',
    };

    mockList.mockResolvedValue({ items: [summaryItem], total: 1 });
    mockGet.mockResolvedValue(detailItem);

    renderAnnouncementsPage();

    const editButton = await screen.findByRole('button', { name: '编辑' });
    await user.click(editButton);

    await waitFor(() => {
      expect(mockGet).toHaveBeenCalledWith(summaryItem.id, expect.any(AbortSignal));
    });

    expect(await screen.findByLabelText('标题')).toHaveValue('测试');
    expect(screen.getByLabelText('摘要')).toHaveValue('测试摘要');
    expect(screen.getByLabelText('正文')).toHaveValue('测试正文内容');
    expect(screen.getByLabelText('需要确认')).toBeChecked();
    expect(screen.getByLabelText('全体在职用户')).not.toBeChecked();
    expect(screen.getByTestId('mock-departments')).toHaveAttribute(
      'data-value',
      JSON.stringify(['01a2830d-b057-7807-aee6-b03c91c2e16f']),
    );
    expect(screen.getByTestId('mock-roles')).toHaveAttribute(
      'data-value',
      JSON.stringify(['role-1']),
    );
    expect(screen.getByTestId('mock-users')).toHaveAttribute(
      'data-value',
      JSON.stringify(['user-1']),
    );
    expect(screen.getByText('附件 1')).toBeInTheDocument();
  });

  it('hides specific audience selectors when audience.all is true and saves updated values', async () => {
    const user = userEvent.setup({ delay: null });

    const summaryItem: AnnouncementSummaryView = {
      id: 'draft-all-id',
      version: 'v-1',
      title: '全员公告',
      summary: null,
      requireAcknowledgement: false,
      createdAtUtc: '2026-12-18T01:00:00Z',
      publishedAtUtc: null,
      withdrawnAtUtc: null,
      canEdit: true,
      status: 'Draft',
    };

    const detailItem: AnnouncementView = {
      id: summaryItem.id,
      version: summaryItem.version,
      title: '全员公告',
      body: '全员正文',
      summary: null,
      audience: {
        all: true,
        departments: [],
        roles: [],
        users: [],
      },
      requireAcknowledgement: false,
      files: [],
      publishedAtUtc: null,
      withdrawnAtUtc: null,
      status: 'Draft',
    };

    mockList.mockResolvedValue({ items: [summaryItem], total: 1 });
    mockGet.mockResolvedValue(detailItem);
    mockSave.mockResolvedValue(detailItem);

    renderAnnouncementsPage();

    await user.click(await screen.findByRole('button', { name: '编辑' }));

    expect(await screen.findByLabelText('标题')).toHaveValue('全员公告');
    expect(screen.getByLabelText('全体在职用户')).toBeChecked();
    expect(screen.queryByTestId('mock-departments')).not.toBeInTheDocument();

    const titleInput = screen.getByLabelText('标题');
    await user.clear(titleInput);
    await user.type(titleInput, '全员公告-已修改');

    await user.click(screen.getByRole('button', { name: '保存草稿' }));

    await waitFor(() => {
      expect(mockSave).toHaveBeenCalledWith(summaryItem.id, {
        title: '全员公告-已修改',
        summary: null,
        body: '全员正文',
        requireAcknowledgement: false,
        version: 'v-1',
        files: [],
        audience: {
          all: true,
          departments: [],
          roles: [],
          users: [],
        },
      });
    });
  });
});
