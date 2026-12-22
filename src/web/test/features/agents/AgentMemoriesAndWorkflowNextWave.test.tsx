import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { render, screen } from '@testing-library/react';
import { App as AntdApp } from 'antd';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import type * as AgentsApiModule from '@/features/agents/api';
import { AgentMemoriesDrawer } from '@/features/agents/components/AgentMemoriesDrawer';
import { WorkflowGraphCanvas } from '@/features/agents/components/WorkflowGraphCanvas';
import { I18nProvider } from '@/shared/i18n';

const mockListMemories = vi.fn();

vi.mock('@/features/agents/api', async (importOriginal) => {
  const actual = await importOriginal<typeof AgentsApiModule>();
  return {
    ...actual,
    agentsApi: {
      ...actual.agentsApi,
      listMemories: (...args: unknown[]) => mockListMemories(...args),
    },
  };
});

vi.mock('@/app/providers/AuthContext', () => ({
  useAuth: () => ({
    hasPermission: (code: string) => code === 'agents.chat' || code === 'agents.manage',
  }),
}));

vi.mock('@/app/providers/UserPreferencesContext', () => ({
  useDisplayFormat: () => ({
    formatDateTime: (v: string) => v,
  }),
}));

function wrap(ui: React.ReactNode) {
  const qc = new QueryClient({
    defaultOptions: { queries: { retry: false } },
  });
  return render(
    <QueryClientProvider client={qc}>
      <I18nProvider locale="zh-CN">
        <AntdApp>{ui}</AntdApp>
      </I18nProvider>
    </QueryClientProvider>,
  );
}

describe('AgentMemoriesDrawer & WorkflowGraphCanvas NextWave', () => {
  beforeEach(() => {
    vi.clearAllMocks();
    mockListMemories.mockResolvedValue([
      {
        id: 'mem-1',
        scope: 'User',
        ownerUserId: 'u-1',
        moduleKey: 'monitoring',
        requiredPermission: null,
        category: 'Preference',
        content: '排查报告优先使用中文表格呈现根因与建议',
        keywords: '报告,表格',
        sourceSessionId: null,
        importance: 5,
        isPinned: true,
        lastAccessedAtUtc: null,
        createdAtUtc: '2026-12-19T08:00:00Z',
        updatedAtUtc: '2026-12-19T08:00:00Z',
        rowVersion: 'rv-mem-1',
      },
    ]);
  });

  it('renders personal long-term memories in drawer', async () => {
    wrap(<AgentMemoriesDrawer open onClose={() => undefined} />);
    expect(await screen.findByText('排查报告优先使用中文表格呈现根因与建议')).toBeInTheDocument();
  });

  it('renders Magentic and WriterCritic topology graphs', () => {
    const { rerender } = wrap(
      <WorkflowGraphCanvas
        pattern="Magentic"
        graph={{
          requirePlanSignoff: true,
          nodes: [
            { nodeId: 'mgr', agentSlug: 'ops-troubleshooter', displayName: '总控规划' },
            { nodeId: 'spec1', agentSlug: 'audit-compliance-analyst', displayName: '审计专家' },
          ],
          edges: [],
        }}
      />,
    );
    expect(screen.getByTestId('workflow-node-mgr')).toBeInTheDocument();
    expect(screen.getByTestId('workflow-node-spec1')).toBeInTheDocument();

    rerender(
      <QueryClientProvider client={new QueryClient()}>
        <I18nProvider locale="zh-CN">
          <AntdApp>
            <WorkflowGraphCanvas
              pattern="WriterCritic"
              graph={{
                nodes: [
                  { nodeId: 'writer', agentSlug: 'ops-troubleshooter', displayName: '主笔撰写' },
                  { nodeId: 'critic', agentSlug: 'audit-compliance-analyst', displayName: '质量评审' },
                ],
                edges: [],
              }}
            />
          </AntdApp>
        </I18nProvider>
      </QueryClientProvider>,
    );
    expect(screen.getByTestId('workflow-node-writer')).toBeInTheDocument();
    expect(screen.getByTestId('workflow-node-critic')).toBeInTheDocument();
  });
});
