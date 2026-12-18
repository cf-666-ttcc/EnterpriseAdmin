import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { App as AntdApp } from 'antd';
import { MemoryRouter } from 'react-router-dom';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { RecurringJobsPage } from '@/features/jobs/pages/RecurringJobsPage';
import { I18nProvider } from '@/shared/i18n';

const mockListTemplates = vi.fn();
const mockListTasks = vi.fn();
const mockCreateTask = vi.fn();
const mockTriggerTask = vi.fn();

vi.mock('@/features/jobs/api', () => ({
  recurringTasksApi: {
    listTemplates: (...args: unknown[]) => mockListTemplates(...args),
    list: (...args: unknown[]) => mockListTasks(...args),
    create: (...args: unknown[]) => mockCreateTask(...args),
    update: vi.fn(),
    toggle: vi.fn(),
    trigger: (...args: unknown[]) => mockTriggerTask(...args),
    remove: vi.fn(),
  },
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

const renderPage = () => {
  const qc = new QueryClient({
    defaultOptions: { queries: { retry: false } },
  });
  return render(
    <QueryClientProvider client={qc}>
      <I18nProvider locale="zh-CN">
        <AntdApp>
          <MemoryRouter>
            <RecurringJobsPage />
          </MemoryRouter>
        </AntdApp>
      </I18nProvider>
    </QueryClientProvider>,
  );
};

describe('RecurringJobsPage', () => {
  beforeEach(() => {
    vi.clearAllMocks();
    mockListTemplates.mockResolvedValue([
      {
        templateKey: 'maintenance.expired-file-cleanup',
        displayName: '过期私有文件清理',
        description: '自动清理过期文件',
        defaultCron: '*/10 * * * *',
        defaultPayloadJson: '{}',
        ownerModuleKey: 'jobs',
        moduleEnabled: true,
      },
      {
        templateKey: 'positions.export',
        displayName: '岗位定时导出',
        description: '导出岗位清单',
        defaultCron: '0 2 * * *',
        defaultPayloadJson: '{"isActive":true}',
        ownerModuleKey: 'transfers',
        moduleEnabled: true,
      },
    ]);
    mockListTasks.mockResolvedValue({
      items: [
        {
          id: 'task-1',
          taskKey: 'maintenance.expired-file-cleanup',
          name: '过期私有文件自动清理',
          description: null,
          templateKey: 'maintenance.expired-file-cleanup',
          templateDisplayName: '过期私有文件清理',
          ownerModuleKey: 'jobs',
          templateAvailable: true,
          cronExpression: '*/10 * * * *',
          timezone: 'UTC',
          payloadJson: '{}',
          isEnabled: true,
          isBuiltIn: true,
          lastTriggeredAtUtc: null,
          nextExecutionUtc: '2026-12-18T06:40:00Z',
          createdAtUtc: '2026-12-18T06:00:00Z',
          updatedAtUtc: '2026-12-18T06:00:00Z',
        },
      ],
      total: 1,
      page: 1,
      pageSize: 20,
      hasMore: false,
      nextCursor: null,
    });
    mockCreateTask.mockResolvedValue({ id: 'task-2' });
    mockTriggerTask.mockResolvedValue(undefined);
  });

  it('renders configured recurring tasks, triggers built-in job, and submits create modal', async () => {
    const user = userEvent.setup();
    renderPage();

    await waitFor(() => {
      expect(screen.getByText('过期私有文件自动清理')).toBeInTheDocument();
    });

    await user.click(screen.getByTestId('recurring-trigger-maintenance.expired-file-cleanup'));
    await waitFor(() => {
      expect(mockTriggerTask).toHaveBeenCalledWith('task-1');
    });

    await user.click(screen.getByTestId('recurring-create-btn'));
    await user.type(screen.getByTestId('recurring-task-key-input'), 'positions.daily');
    await user.type(screen.getByTestId('recurring-task-name-input'), '每日岗位导出');
    await user.click(screen.getByRole('button', { name: /创\s*建|Create/i }));

    await waitFor(() => {
      expect(mockCreateTask).toHaveBeenCalledWith(
        expect.objectContaining({
          taskKey: 'positions.daily',
          name: '每日岗位导出',
          cronExpression: '*/10 * * * *',
          timezone: 'Asia/Shanghai',
          isEnabled: true,
        }),
      );
    });
  });
});
