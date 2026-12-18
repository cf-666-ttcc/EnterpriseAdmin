import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { App as AntdApp } from 'antd';
import { MemoryRouter } from 'react-router-dom';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { ApiError } from '@/api/client';
import { ScheduleEditorDrawer } from '@/features/schedules/components/ScheduleEditorDrawer';
import type { JobScheduleDto, SchedulableJobCatalogItem } from '@/features/schedules/types';
import { I18nProvider } from '@/shared/i18n';

const mockPreview = vi.fn();
const mockGet = vi.fn();
const mockUpdate = vi.fn();
const mockCreate = vi.fn();

vi.mock('@/features/schedules/api', () => ({
  schedulesApi: {
    preview: (...args: unknown[]) => mockPreview(...args),
    get: (...args: unknown[]) => mockGet(...args),
    update: (...args: unknown[]) => mockUpdate(...args),
    create: (...args: unknown[]) => mockCreate(...args),
  },
}));

vi.mock('@/app/providers/UserPreferencesContext', () => ({
  useDisplayFormat: () => ({
    displayConfig: {
      timezone: 'Asia/Shanghai',
      dateFormat: 'YYYY-MM-DD',
    },
    formatDateTime: (v?: string | null) => v ?? '-',
  }),
}));

vi.mock('@/shared/components/OrgSelectors', () => ({
  UserSelect: () => <div data-testid="mock-user-select" />,
}));

const CATALOG: SchedulableJobCatalogItem[] = [
  {
    jobType: 'file-cleanup',
    displayName: 'Expired File Cleanup',
    moduleKey: 'jobs',
    currentPayloadVersion: 1,
    supportedPayloadVersions: [1],
    executionIdentity: 'SystemMaintenance',
    defaultMisfirePolicy: 'Skip',
    supportsOverlap: false,
    allowManualCreate: true,
    description: 'Clean up expired files',
  },
];

function renderDrawer(editingId: string | null, onClose = vi.fn()) {
  const qc = new QueryClient({
    defaultOptions: {
      queries: { retry: false },
      mutations: { retry: false },
    },
  });
  return {
    onClose,
    ...render(
      <MemoryRouter>
        <I18nProvider locale="en-US">
          <QueryClientProvider client={qc}>
            <AntdApp>
              <ScheduleEditorDrawer
                open
                editingId={editingId}
                catalog={CATALOG}
                onClose={onClose}
              />
            </AntdApp>
          </QueryClientProvider>
        </I18nProvider>
      </MemoryRouter>,
    ),
  };
}

describe('ScheduleEditorDrawer', () => {
  beforeEach(() => {
    mockPreview.mockReset();
    mockGet.mockReset();
    mockUpdate.mockReset();
    mockCreate.mockReset();
  });

  it('previews next runs in create mode and renders occurrences', async () => {
    const user = userEvent.setup({ delay: null });
    mockPreview.mockResolvedValueOnce({
      timezone: 'Asia/Shanghai',
      description: '每天 02:00',
      descriptionEn: 'At 02:00 AM daily',
      occurrences: [
        {
          scheduledAtUtc: '2026-12-18T18:00:00Z',
          localTime: '2026-12-19 02:00:00',
          kind: 'Normal',
          note: null,
        },
      ],
      skippedSlots: [],
      dstNotes: [],
    });

    renderDrawer(null);

    await user.click(screen.getByTestId('schedule-preview-btn'));

    await waitFor(() => {
      expect(mockPreview).toHaveBeenCalledWith(
        expect.objectContaining({
          scheduleKind: 'Cron',
          cronExpression: '0 2 * * *',
          timezone: 'Asia/Shanghai',
          count: 5,
        }),
      );
    });

    expect(await screen.findByTestId('schedule-preview-result')).toBeInTheDocument();
    expect(screen.getByText('At 02:00 AM daily')).toBeInTheDocument();
    expect(screen.getByText('2026-12-19 02:00:00')).toBeInTheDocument();
  });

  it('loads OneShot schedule in its schedule timezone, submits converted UTC ISO, and surfaces 409 conflicts', async () => {
    const user = userEvent.setup({ delay: null });
    const existing: JobScheduleDto = {
      id: 'sched-1',
      name: 'One-shot New York',
      jobType: 'file-cleanup',
      payloadVersion: 1,
      payloadJson: '{}',
      scheduleKind: 'OneShot',
      cronExpression: null,
      // 2026-07-15 09:30:00 in America/New_York (EDT UTC-4)
      oneShotAtUtc: '2026-07-15T13:30:00Z',
      timezone: 'America/New_York',
      ownerId: 'u-1',
      ownerName: 'Admin',
      ownerActive: true,
      executionIdentity: 'SystemMaintenance',
      overlapPolicy: 'Skip',
      misfirePolicy: 'Skip',
      status: 'Active',
      pauseReason: null,
      needsHandover: false,
      nextRunAtUtc: '2026-07-15T13:30:00Z',
      lastRunAtUtc: null,
      lastRunStatus: null,
      sourceModuleKey: 'jobs',
      sourceResourceType: null,
      sourceResourceId: null,
      expiresAtUtc: null,
      rowVersion: 'rv-1',
      createdAtUtc: '2026-07-01T00:00:00Z',
      updatedAtUtc: '2026-07-01T00:00:00Z',
    };
    mockGet.mockResolvedValue(existing);
    mockUpdate.mockRejectedValueOnce(
      new ApiError({
        message: 'Schedule version changed',
        kind: 'http',
        status: 409,
        problem: { status: 409, code: 'CONFLICT', detail: 'Concurrent modification' },
      }),
    );

    renderDrawer('sched-1');

    const nameInput = await screen.findByTestId('schedule-name-input');
    await waitFor(() => {
      expect(nameInput).toHaveValue('One-shot New York');
    });

    await user.click(screen.getByRole('button', { name: 'Save' }));

    await waitFor(() => {
      expect(mockUpdate).toHaveBeenCalledWith(
        'sched-1',
        expect.objectContaining({
          rowVersion: 'rv-1',
          scheduleKind: 'OneShot',
          timezone: 'America/New_York',
          oneShotAtUtc: '2026-07-15T13:30:00.000Z',
        }),
      );
    });

    expect(await screen.findByText('Record Version Changed')).toBeInTheDocument();
  });
});
