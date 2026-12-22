import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { App as AntdApp } from 'antd';
import { MemoryRouter } from 'react-router-dom';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import type * as AgentsApiModule from '@/features/agents/api';
import { AgentSkillsPage } from '@/features/agents/pages/AgentSkillsPage';
import type { AgentSkillDto } from '@/features/agents/types';
import { I18nProvider } from '@/shared/i18n';

const mockListSkills = vi.fn();
const mockCreateSkill = vi.fn();
const mockUpdateSkill = vi.fn();
const mockDeleteSkill = vi.fn();

vi.mock('@/features/agents/api', async (importOriginal) => {
  const actual = await importOriginal<typeof AgentsApiModule>();
  return {
    ...actual,
    agentsApi: {
      ...actual.agentsApi,
      listSkills: (...args: unknown[]) => mockListSkills(...args),
      createSkill: (...args: unknown[]) => mockCreateSkill(...args),
      updateSkill: (...args: unknown[]) => mockUpdateSkill(...args),
      deleteSkill: (...args: unknown[]) => mockDeleteSkill(...args),
    },
  };
});

vi.mock('@/app/providers/UserPreferencesContext', () => ({
  useDisplayFormat: () => ({
    formatDateTime: (v: string) => v,
  }),
}));

const sampleSkill: AgentSkillDto = {
  id: '01950000-0000-7000-8000-000000000501',
  name: 'PG 慢查询 SOP',
  slug: 'pg-slow-query-sop',
  category: 'database',
  description: '排查慢查询与连接池耗尽步骤',
  contentMarkdown: '# Step 1\nCheck pg_stat_activity',
  requiredPermission: 'monitoring.read',
  isEnabled: true,
  sortOrder: 0,
  createdAtUtc: '2026-12-18T10:00:00Z',
  updatedAtUtc: '2026-12-18T10:00:00Z',
  rowVersion: '11111111-1111-1111-1111-111111111111',
};

describe('AgentSkillsPage', () => {
  beforeEach(() => {
    vi.clearAllMocks();
    mockListSkills.mockResolvedValue([sampleSkill]);
    mockCreateSkill.mockResolvedValue(sampleSkill);
  });

  it('renders runbook table and creates a new database runbook', async () => {
    const user = userEvent.setup();
    const qc = new QueryClient({ defaultOptions: { queries: { retry: false } } });

    render(
      <QueryClientProvider client={qc}>
        <I18nProvider locale="zh-CN">
          <AntdApp>
            <MemoryRouter>
              <AgentSkillsPage />
            </MemoryRouter>
          </AntdApp>
        </I18nProvider>
      </QueryClientProvider>,
    );

    await waitFor(() => {
      expect(screen.getByText('PG 慢查询 SOP')).toBeInTheDocument();
      expect(screen.getByText('pg-slow-query-sop')).toBeInTheDocument();
    });

    await user.click(screen.getByTestId('skill-add-btn'));
    await user.type(screen.getByLabelText('手册名称'), '缓存击穿 SOP');
    await user.type(screen.getByLabelText('命名空间标识（Slug）'), 'cache-miss-sop');
    await user.type(screen.getByLabelText('摘要说明'), '缓存失效风暴应急排查');
    await user.type(screen.getByLabelText('Markdown 正文'), '# Check hit ratio');

    await user.click(screen.getByRole('button', { name: '保 存' }));

    await waitFor(() => {
      expect(mockCreateSkill).toHaveBeenCalledWith(
        expect.objectContaining({
          name: '缓存击穿 SOP',
          slug: 'cache-miss-sop',
          category: 'operations',
          description: '缓存失效风暴应急排查',
          contentMarkdown: '# Check hit ratio',
          isEnabled: true,
        }),
      );
    });
  });
});
